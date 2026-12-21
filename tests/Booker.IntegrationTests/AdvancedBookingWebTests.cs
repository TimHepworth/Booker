using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Booker.Application.Booking;
using Booker.Application.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>
/// Phase 6 through HTTP: the same diary and set-up screens for a business whose template turns recurrence, packages
/// and terms on (private tutors) and one with none of them; the screens and editor parts follow the configuration.
/// </summary>
public sealed partial class AdvancedBookingWebTests(SqlServerFixture sql)
{
    private const short PrivateTutors = 602;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IServiceProvider Services => sql.Web.Services;

    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);

    [Fact]
    public async Task A_tutor_books_a_weekly_series_pays_with_a_package_and_cancels_the_rest_of_the_series()
    {
        var world = await BookingWorld.CreateAsync(Services, "Web Tutor", Ct);
        using (var setup = Services.CreateScope())
        {
            await setup.ServiceProvider.GetRequiredService<TenantConfigurationService>().ApplyIndustryAsync(world.Owner.TenantId, world.Owner.UserId, PrivateTutors, Ct);
        }

        var tutor = await world.StaffAsync("Tutor", Ct, 8, 20);
        var maths = await world.ServiceAsync("Maths", 60, Ct, staffIds: [tutor]);
        var pupil = await world.CustomerAsync("Pupil", Ct);
        using var client = await SignInAsync(world);

        // The template's capabilities show up in the diary configuration and the navigation; the others don't.
        var html = await client.GetHtmlAsync("/app/diary");
        var config = JsonDocument.Parse(ConfigJson().Match(html).Groups["json"].Value).RootElement;
        Assert.Equal(["Weekly", "Fortnightly"], config.GetProperty("repeatFrequencies").EnumerateArray().Select(f => f.GetProperty("code").GetString()));
        Assert.True(config.GetProperty("packages").GetBoolean());
        Assert.False(config.GetProperty("waitingList").GetBoolean());
        Assert.Contains("data-kb-nav=\"packages\"", html, StringComparison.Ordinal);
        Assert.Contains("data-kb-nav=\"schedule-periods\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("data-kb-nav=\"service-areas\"", html, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await client.Http.GetAsync(new Uri("/app/service-areas", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.Http.GetAsync(new Uri("/app/resource-combinations", UriKind.Relative), Ct)).StatusCode);

        // A term, and a package sold at the desk.
        var start = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(7);
        while (start.DayOfWeek != DayOfWeek.Monday)
        {
            start = start.AddDays(1);
        }

        var term = await client.PostFormAsync("/app/schedule-periods", "/app/schedule-periods", new Dictionary<string, string>
        {
            ["Name"] = "Spring term", ["Kind"] = "Term", ["StartDate"] = start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["EndDate"] = start.AddDays(20).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), ["IsActive"] = "true",
        });
        Assert.Equal(HttpStatusCode.Redirect, term.StatusCode);
        Assert.Contains("Spring term", await client.GetHtmlAsync("/app/schedule-periods"), StringComparison.Ordinal);

        var saved = await client.PostFormAsync("/app/packages", "/app/packages", new Dictionary<string, string>
        {
            ["Name"] = "Ten lessons", ["ServiceId"] = Text(maths), ["SessionCount"] = "10", ["Price"] = "250", ["ValidityDays"] = "365", ["IsActive"] = "true",
        });
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        int packageId;
        int periodId;
        using (var scope = Services.CreateScope())
        {
            packageId = (await scope.ServiceProvider.GetRequiredService<PackageService>().ListPackagesAsync(world.Owner.TenantId, Ct)).Single().ServicePackageId;
            periodId = (await scope.ServiceProvider.GetRequiredService<Application.Management.ISchedulePeriodRepository>().ListAsync(world.Owner.TenantId, Ct)).Single().SchedulePeriodId;
        }

        var sold = await client.PostFormAsync($"/app/customers/{pupil}", $"/app/customers/{pupil}/packages", new Dictionary<string, string> { ["servicePackageId"] = Text(packageId) });
        Assert.Equal(HttpStatusCode.Redirect, sold.StatusCode);
        Assert.Contains("data-kb-customer-package", await client.GetHtmlAsync($"/app/customers/{pupil}"), StringComparison.Ordinal);
        long owned;
        using (var scope = Services.CreateScope())
        {
            owned = (await scope.ServiceProvider.GetRequiredService<PackageService>().ListForCustomerAsync(world.Owner.TenantId, pupil, Ct)).Single().CustomerPackageId;
        }

        var options = await GetJsonAsync(client, $"/app/diary/customers/{pupil}/packages?service={maths}");
        Assert.Equal(owned, Assert.Single(options.EnumerateArray()).GetProperty("id").GetInt64());

        // Weekly within the term: the term (three weeks) stops the series before the six lessons asked for.
        var token = await client.GetMetaTokenAsync("/app/diary");
        var created = await PostAsync(client, token, "/app/diary/appointments", new()
        {
            ["CustomerId"] = Text(pupil), ["ServiceId"] = Text(maths), ["StaffId"] = Text(tutor), ["Date"] = start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["Time"] = "16:00", ["RepeatFrequency"] = "Weekly", ["RepeatInterval"] = "1", ["RepeatCount"] = "6", ["RepeatPeriodId"] = Text(periodId),
            ["CustomerPackageId"] = Text(owned),
        });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var first = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetInt64();

        var details = await GetJsonAsync(client, $"/app/diary/appointments/{first}");
        Assert.True(details.GetProperty("inSeries").GetBoolean());
        var extras = await GetJsonAsync(client, $"/app/diary/appointments/{first}/extras");
        Assert.Contains("3", extras.GetProperty("series").GetProperty("summary").GetString(), StringComparison.Ordinal);
        Assert.Empty(extras.GetProperty("series").GetProperty("conflicts").EnumerateArray());
        Assert.Contains("9 left", extras.GetProperty("attendees")[0].GetProperty("package").GetString(), StringComparison.Ordinal);

        // Cancel this and following, from the first lesson: the whole series is cancelled, and the package session comes back.
        var cancelled = await PostAsync(client, token, $"/app/diary/appointments/{first}/status", new()
        {
            ["status"] = "Cancelled", ["rowVersion"] = details.GetProperty("rowVersion").GetString()!, ["scope"] = "following",
        });
        Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        using (var scope = Services.CreateScope())
        {
            var series = (await scope.ServiceProvider.GetRequiredService<RecurrenceService>().GetSeriesAsync(world.Owner.TenantId,
                (await scope.ServiceProvider.GetRequiredService<IAppointmentRepository>().GetAsync(world.Owner.TenantId, first, Ct))!.Appointment.RecurrenceRuleId!.Value, Ct))!;
            Assert.Equal(3, series.Occurrences.Count);
            Assert.All(series.Occurrences, o => Assert.Equal("Cancelled", o.StatusCode));
            Assert.Equal(0, (await scope.ServiceProvider.GetRequiredService<PackageService>().ListForCustomerAsync(world.Owner.TenantId, pupil, Ct)).Single().SessionsUsed);
        }
    }

    [Fact]
    public async Task A_business_without_the_capabilities_gets_no_screens_and_its_diary_refuses_repeats()
    {
        var world = await BookingWorld.CreateAsync(Services, "Web Plain", Ct);
        var anna = await world.StaffAsync("Anna", Ct);
        var cut = await world.ServiceAsync("Cut", 30, Ct, staffIds: [anna]);
        var alice = await world.CustomerAsync("Alice", Ct);
        using var client = await SignInAsync(world);

        var html = await client.GetHtmlAsync("/app/diary");
        var config = JsonDocument.Parse(ConfigJson().Match(html).Groups["json"].Value).RootElement;
        Assert.Empty(config.GetProperty("repeatFrequencies").EnumerateArray());
        Assert.False(config.GetProperty("packages").GetBoolean());
        Assert.DoesNotContain("data-kb-repeat", html, StringComparison.Ordinal);
        Assert.DoesNotContain("data-kb-nav=\"packages\"", html, StringComparison.Ordinal);
        foreach (var path in new[] { "/app/packages", "/app/service-areas", "/app/schedule-periods", "/app/resource-combinations" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await client.Http.GetAsync(new Uri(path, UriKind.Relative), Ct)).StatusCode);
        }

        var token = await client.GetMetaTokenAsync("/app/diary");
        var refused = await PostAsync(client, token, "/app/diary/appointments", new()
        {
            ["CustomerId"] = Text(alice), ["ServiceId"] = Text(cut), ["Date"] = "2030-06-03", ["Time"] = "10:00", ["RepeatFrequency"] = "Weekly", ["RepeatCount"] = "4",
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        Assert.Equal("Recurrence.Disabled", (await refused.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());

        // A plain booking still works, and its extras are empty.
        var booked = await PostAsync(client, token, "/app/diary/appointments", new()
        {
            ["CustomerId"] = Text(alice), ["ServiceId"] = Text(cut), ["Date"] = "2030-06-03", ["Time"] = "10:00",
        });
        Assert.Equal(HttpStatusCode.OK, booked.StatusCode);
        var id = (await booked.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetInt64();
        var extras = await GetJsonAsync(client, $"/app/diary/appointments/{id}/extras");
        Assert.Equal(JsonValueKind.Null, extras.GetProperty("series").ValueKind);
        Assert.Empty(extras.GetProperty("attendees").EnumerateArray());
        Assert.Empty(extras.GetProperty("links").EnumerateArray());
    }

    // ------------------------------------------------------------------ Helpers

    private async Task<WebClient> SignInAsync(BookingWorld world)
    {
        var client = new WebClient(sql.Web);
        await client.LoginAsync(world.Owner.Email, world.Owner.Password);
        return client;
    }

    private static async Task<JsonElement> GetJsonAsync(WebClient client, string path)
    {
        var response = await client.Http.GetAsync(new Uri(path, UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static async Task<HttpResponseMessage> PostAsync(WebClient client, string token, string path, Dictionary<string, string> fields)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(path, UriKind.Relative)) { Content = new FormUrlEncodedContent(fields) };
        request.Headers.Add("RequestVerificationToken", token);
        return await client.Http.SendAsync(request, Ct);
    }

    [GeneratedRegex("""<script type="application/json" id="kb-diary-config"[^>]*>(?<json>.*?)</script>""", RegexOptions.Singleline)]
    private static partial Regex ConfigJson();
}
