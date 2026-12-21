using System.Net;
using Booker.Application.Management;
using Booker.Domain.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>
/// Phase 3 through HTTP: the management screens render for a business, and one business's record ids in a URL or
/// form are refused for another business (the tenant always comes from the signed-in member, never the request).
/// </summary>
public sealed class ManagementWebTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private BookerWebFactory Web => sql.Web;

    [Theory]
    [InlineData("/app/customers")]
    [InlineData("/app/customers/new")]
    [InlineData("/app/staff")]
    [InlineData("/app/staff/new")]
    [InlineData("/app/services")]
    [InlineData("/app/services/new")]
    [InlineData("/app/locations")]
    [InlineData("/app/locations/new")]
    [InlineData("/app/onboarding/3")]
    public async Task Management_pages_render_for_the_owner(string path)
    {
        var owner = await TestData.CreateOwnerAsync(Web.Services, "Render Check");
        using var client = new WebClient(Web);
        await client.LoginAsync(owner.Email, owner.Password);

        var response = await client.Http.GetAsync(new Uri(path, UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Resources_are_not_offered_when_the_template_does_not_use_them()
    {
        var owner = await TestData.CreateOwnerAsync(Web.Services, "No Resources");
        using var client = new WebClient(Web);
        await client.LoginAsync(owner.Email, owner.Password);

        Assert.Equal(HttpStatusCode.NotFound, (await client.Http.GetAsync(new Uri("/app/resources", UriKind.Relative), Ct)).StatusCode);
        Assert.DoesNotContain("href=\"/app/resources\"", await client.GetHtmlAsync("/app"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Another_business_records_are_not_found_through_the_screens()
    {
        var victim = await TestData.CreateOwnerAsync(Web.Services, "Victim Web");
        var attacker = await TestData.CreateOwnerAsync(Web.Services, "Attacker Web");
        long customerId;
        int staffId, serviceId, locationId;
        using (var scope = Web.Services.CreateScope())
        {
            var actor = new Actor(victim.TenantId, victim.UserId);
            customerId = await scope.ServiceProvider.GetRequiredService<ICustomerRepository>().CreateAsync(actor,
                new CustomerInput("Private Person", null, null, null, null, null, true, true, null), Ct);
            staffId = await scope.ServiceProvider.GetRequiredService<IStaffRepository>().CreateAsync(actor,
                new StaffInput("Private Staff", null, null, "blue", true, 0, null), Ct);
            serviceId = await scope.ServiceProvider.GetRequiredService<IServiceRepository>().CreateAsync(actor,
                new ServiceInput(null, "Private Service", null, 30, PricingMode.Free, null, 0, 0, 1, "blue", true, 0, []), Ct);
            locationId = await scope.ServiceProvider.GetRequiredService<ILocationRepository>().CreateAsync(actor,
                new LocationInput("Private Location", "Europe/London", null, 0, null), Ct);
        }

        using var client = new WebClient(Web);
        await client.LoginAsync(attacker.Email, attacker.Password);

        foreach (var path in new[] { $"/app/customers/{customerId}", $"/app/staff/{staffId}", $"/app/services/{serviceId}", $"/app/locations/{locationId}" })
        {
            var response = await client.Http.GetAsync(new Uri(path, UriKind.Relative), Ct);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        // Posting to the victim's records from the attacker's own form is refused and changes nothing.
        var archive = await client.PostFormAsync("/app/customers", $"/app/customers/{customerId}/archive",
            new Dictionary<string, string> { ["archived"] = "true" });
        Assert.Equal(HttpStatusCode.NotFound, archive.StatusCode);
        var note = await client.PostFormAsync("/app/customers", $"/app/customers/{customerId}/notes",
            new Dictionary<string, string> { ["body"] = "Planted" });
        Assert.Equal(HttpStatusCode.NotFound, note.StatusCode);

        using var check = Web.Services.CreateScope();
        var details = await check.ServiceProvider.GetRequiredService<ICustomerRepository>().GetAsync(victim.TenantId, customerId, true, Ct);
        Assert.False(details!.Customer.IsArchived);
        Assert.Empty(details.Notes);
    }
}
