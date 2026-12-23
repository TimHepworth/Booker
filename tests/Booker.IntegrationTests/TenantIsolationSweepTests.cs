using System.Net;
using Booker.Application.Management;
using Booker.Domain.Configuration;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>
/// Phase 15 tenant isolation sweep: business A's data is given a unique marker; then, signed in to business B, every
/// business-area page with an id in its route is requested with every one of A's ids, and every business-area form
/// with an id is posted with them. B never sees A's marker, and nothing of A's changes. Routes are read from the
/// application's own endpoint table, so pages added later are swept without a test change.
/// </summary>
public sealed class TenantIsolationSweepTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Tables holding A's records, by the id column the routes take.</summary>
    private static readonly string[] IdQueries =
    [
        "SELECT AppointmentId FROM dbo.KB_Appointments WHERE TenantId = @t",
        "SELECT CustomerId FROM dbo.KB_Customers WHERE TenantId = @t",
        "SELECT StaffId FROM dbo.KB_Staff WHERE TenantId = @t",
        "SELECT ServiceId FROM dbo.KB_Services WHERE TenantId = @t",
        "SELECT ResourceId FROM dbo.KB_Resources WHERE TenantId = @t",
        "SELECT ResourceTypeId FROM dbo.KB_ResourceTypes WHERE TenantId = @t",
        "SELECT LocationId FROM dbo.KB_Locations WHERE TenantId = @t",
    ];

    [Fact]
    public async Task Another_business_never_sees_or_changes_this_businesss_records_through_any_page_with_an_id()
    {
        var marker = "ZQX" + Guid.NewGuid().ToString("N")[..10];
        var (tenantA, ids) = await BusinessWithMarkedRecordsAsync(marker);
        var before = await FingerprintAsync(tenantA);

        var owner = await TestData.CreateOwnerAsync(sql.Web.Services, "Sweep Outsider");
        using var client = new WebClient(sql.Web);
        await client.LoginAsync(owner.Email, TestData.Password);
        var token = await client.GetFormTokenAsync("/app/customers");

        var (gets, posts) = BusinessRoutesWithOneId();
        Assert.True(gets.Count >= 10, $"Only {gets.Count} GET routes with an id.");
        Assert.True(posts.Count >= 20, $"Only {posts.Count} POST routes with an id.");

        Assert.True(ids.Count >= 4, $"Only {ids.Count} ids.");
        var leaks = new List<string>();
        var requests = 0;
        foreach (var route in gets)
        {
            foreach (var id in ids)
            {
                var path = Fill(route, id);
                using var response = await client.Http.GetAsync(new Uri(path, UriKind.Relative), Ct);
                requests++;
                var body = await response.Content.ReadAsStringAsync(Ct);
                if (body.Contains(marker, StringComparison.Ordinal))
                {
                    leaks.Add($"GET {path} → {(int)response.StatusCode}");
                }
            }
        }

        foreach (var route in posts)
        {
            foreach (var id in ids)
            {
                var path = Fill(route, id);
                using var content = new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token });
                using var response = await client.Http.PostAsync(new Uri(path, UriKind.Relative), content, Ct);
                requests++;
                Assert.NotEqual(HttpStatusCode.InternalServerError, response.StatusCode);
                var body = await response.Content.ReadAsStringAsync(Ct);
                if (body.Contains(marker, StringComparison.Ordinal))
                {
                    leaks.Add($"POST {path} → {(int)response.StatusCode}");
                }
            }
        }

        Assert.True(leaks.Count == 0, $"Business A's data reached business B ({leaks.Count} of {requests} requests):\n" + string.Join('\n', leaks));
        Assert.Equal(before, await FingerprintAsync(tenantA));
        Assert.Equal((gets.Count + posts.Count) * ids.Count, requests);
    }

    private async Task<(int TenantId, List<long> Ids)> BusinessWithMarkedRecordsAsync(string marker)
    {
        var world = await BookingWorld.CreateAsync(sql.Web.Services, "Sweep " + marker, Ct);
        var staff = await world.StaffAsync("Staff " + marker, Ct);
        var type = await world.ResourceTypeAsync("Room" + marker[3..], pooled: false, Ct);
        await world.ResourceAsync(type, "Room " + marker, 4, Ct);
        var service = await world.ServiceAsync("Service " + marker, 60, Ct, staffIds: [staff]);
        var customer = await world.CustomerAsync("Customer " + marker, Ct);

        // Ids are numbered within each business, so A gets several of each kind: B, which has almost nothing, then
        // asks for ids that exist only in A.
        for (var i = 2; i <= 4; i++)
        {
            await world.CustomerAsync($"Customer {i} {marker}", Ct);
            await world.StaffAsync($"Staff {i} {marker}", Ct);
            await world.ServiceAsync($"Service {i} {marker}", 30, Ct, staffIds: [staff]);
        }
        using (var scope = sql.Web.Services.CreateScope())
        {
            await BookingWorld.Engine(scope).CreateAsync(world.Request(BookingWorld.At(10), service, customer, r => r with { Title = "Appointment " + marker }), Ct);
            await scope.ServiceProvider.GetRequiredService<ILocationRepository>()
                .CreateAsync(world.Actor, new LocationInput("Location " + marker, "Europe/London", null, 1, null), Ct);
        }

        var ids = new List<long>();
        await using var connection = await sql.OpenAdminAsync();
        foreach (var query in IdQueries)
        {
            await using var command = new SqlCommand(query, connection);
            command.Parameters.AddWithValue("@t", world.Owner.TenantId);
            await using var reader = await command.ExecuteReaderAsync(Ct);
            while (await reader.ReadAsync(Ct))
            {
                ids.Add(Convert.ToInt64(reader.GetValue(0), System.Globalization.CultureInfo.InvariantCulture));
            }
        }

        return (world.Owner.TenantId, ids.Distinct().ToList());
    }

    /// <summary>A fingerprint of business A's rows; any change by the sweep would alter it.</summary>
    private async Task<string> FingerprintAsync(int tenantId)
    {
        const string Query = """
            SELECT CONCAT(
              (SELECT CHECKSUM_AGG(BINARY_CHECKSUM(*)) FROM dbo.KB_Appointments WHERE TenantId = @t), '|',
              (SELECT CHECKSUM_AGG(BINARY_CHECKSUM(*)) FROM dbo.KB_Customers WHERE TenantId = @t), '|',
              (SELECT CHECKSUM_AGG(BINARY_CHECKSUM(*)) FROM dbo.KB_Staff WHERE TenantId = @t), '|',
              (SELECT CHECKSUM_AGG(BINARY_CHECKSUM(*)) FROM dbo.KB_Services WHERE TenantId = @t), '|',
              (SELECT CHECKSUM_AGG(BINARY_CHECKSUM(*)) FROM dbo.KB_Resources WHERE TenantId = @t), '|',
              (SELECT CHECKSUM_AGG(BINARY_CHECKSUM(*)) FROM dbo.KB_Locations WHERE TenantId = @t), '|',
              (SELECT COUNT(*) FROM dbo.KB_AuditLogs WHERE TenantId = @t))
            """;
        await using var connection = await sql.OpenAdminAsync();
        await using var command = new SqlCommand(Query, connection);
        command.Parameters.AddWithValue("@t", tenantId);
        return (string)(await command.ExecuteScalarAsync(Ct))!;
    }

    /// <summary>Business-area routes (/app/…) with exactly one numeric route value, by method.</summary>
    private (List<RoutePattern> Gets, List<RoutePattern> Posts) BusinessRoutesWithOneId()
    {
        var endpoints = sql.Web.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText is { } raw && raw.TrimStart('/').StartsWith("app/", StringComparison.Ordinal))
            .Where(e => e.RoutePattern.Parameters.Count == 1 && e.RoutePattern.ParameterPolicies.TryGetValue(e.RoutePattern.Parameters[0].Name, out var policies)
                        && policies.Any(p => p.Content is "int" or "long"))
            .ToList();
        List<RoutePattern> ByMethod(string method) => [.. endpoints
            .Where(e => e.Metadata.GetMetadata<Microsoft.AspNetCore.Routing.HttpMethodMetadata>()?.HttpMethods.Contains(method) == true)
            .Select(e => e.RoutePattern)
            .DistinctBy(p => p.RawText)];
        return (ByMethod("GET"), ByMethod("POST"));
    }

    private static string Fill(RoutePattern pattern, long id) =>
        "/" + string.Join('/', pattern.PathSegments.Select(segment => string.Concat(segment.Parts.Select(part => part switch
        {
            RoutePatternLiteralPart literal => literal.Content,
            RoutePatternParameterPart => id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            RoutePatternSeparatorPart separator => separator.Content,
            _ => string.Empty,
        }))));
}
