using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Booker.Application.Booking;
using Booker.Application.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>
/// Phase 5 through HTTP: the one diary page and feed serve differently configured businesses; moves, resizes and
/// column changes are re-checked by the engine, and a refusal comes back as a localised reason with nothing changed.
/// </summary>
public sealed partial class DiaryTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IServiceProvider Services => sql.Web.Services;

    [Fact]
    public async Task Switching_template_changes_the_diary_configuration_but_not_the_diary_code()
    {
        var salon = await BookingWorld.CreateAsync(Services, "Diary Salon", Ct);
        using (var scope = Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<TenantConfigurationService>().ApplyIndustryAsync(salon.Owner.TenantId, salon.Owner.UserId, 101, Ct);
        }

        var studio = await BookingWorld.CreateAsync(Services, "Diary Studio", Ct);
        await StudioTemplate.ApplyAsync(sql.OpenAdminAsync, Services, studio.Owner.TenantId, studio.Owner.UserId, Ct);

        var (salonHtml, salonConfig) = await DiaryPageAsync(salon);
        var (studioHtml, studioConfig) = await DiaryPageAsync(studio);

        Assert.Equal("Staff", salonConfig.GetProperty("columnType").GetString());
        Assert.Equal("Stylist", salonConfig.GetProperty("terms").GetProperty("staff").GetString());
        Assert.False(salonConfig.GetProperty("usesResources").GetBoolean());

        Assert.Equal("Resource", studioConfig.GetProperty("columnType").GetString());
        Assert.Equal(30, studioConfig.GetProperty("slotMinutes").GetInt32());
        Assert.Equal(600, studioConfig.GetProperty("dayStartMinute").GetInt32());
        Assert.Equal("Room", studioConfig.GetProperty("terms").GetProperty("resource").GetString());
        Assert.True(studioConfig.GetProperty("variableDuration").GetBoolean());
        Assert.True(studioConfig.GetProperty("showBuffers").GetBoolean());
        Assert.Contains("Fields[BandName]", studioHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("Fields[BandName]", salonHtml, StringComparison.Ordinal);

        // Same page, same script: only the configuration differs.
        Assert.Equal(Script().Match(salonHtml).Value, Script().Match(studioHtml).Value);
        Assert.Matches(DiaryRoot(), salonHtml);
        Assert.Matches(DiaryRoot(), studioHtml);
    }

    [Fact]
    public async Task Feed_returns_the_visible_range_in_local_time_with_shading_and_buffers()
    {
        var world = await BookingWorld.CreateAsync(Services, "Diary Feed", Ct);
        using (var setup = Services.CreateScope())
        {
            // The salon template turns buffers on, so the clean-up time is held after the appointment.
            await setup.ServiceProvider.GetRequiredService<TenantConfigurationService>().ApplyIndustryAsync(world.Owner.TenantId, world.Owner.UserId, 101, Ct);
        }

        var anna = await world.StaffAsync("Anna", Ct);
        var cut = await world.ServiceAsync("Cut", 45, Ct, cleanup: 15, staffIds: [anna]);
        var alice = await world.CustomerAsync("Alice", Ct);
        long inRange;
        using (var scope = Services.CreateScope())
        {
            var engine = BookingWorld.Engine(scope);
            inRange = (await engine.CreateAsync(world.Request(BookingWorld.At(10), cut, alice), Ct)).AppointmentId;
            await engine.CreateAsync(world.Request(BookingWorld.At(10, dayOffset: 2), cut, alice), Ct);
        }

        using var client = await SignInAsync(world);
        var feed = await GetJsonAsync(client, $"/app/diary/feed?start=2030-06-03&days=1&location={world.LocationId}");

        Assert.Equal("Europe/London", feed.GetProperty("timeZone").GetString());
        var appointment = Assert.Single(feed.GetProperty("appointments").EnumerateArray());
        Assert.Equal(inRange, appointment.GetProperty("id").GetInt64());
        Assert.Equal("2030-06-03T10:00", appointment.GetProperty("start").GetString());
        Assert.Equal("2030-06-03T10:45", appointment.GetProperty("end").GetString());
        Assert.Equal("Alice", appointment.GetProperty("customer").GetString());
        var held = Assert.Single(appointment.GetProperty("staff").EnumerateArray());
        Assert.Equal(anna, held.GetProperty("id").GetInt32());
        Assert.Equal("2030-06-03T11:00", held.GetProperty("blockEnd").GetString());

        Assert.Equal("Anna", Assert.Single(feed.GetProperty("staff").EnumerateArray()).GetProperty("name").GetString());

        // Anna works 9–17 and the location opens 8–20: everything else is shaded.
        var shades = feed.GetProperty("unavailable").EnumerateArray()
            .Select(s => (Kind: s.GetProperty("kind").GetString(), From: s.GetProperty("from").GetInt32(), To: s.GetProperty("to").GetInt32()))
            .ToList();
        Assert.Contains(("Staff", 0, 540), shades);
        Assert.Contains(("Staff", 1020, 1440), shades);
        Assert.Contains(("Location", 0, 480), shades);
        Assert.Contains(("Location", 1200, 1440), shades);

        var week = await GetJsonAsync(client, $"/app/diary/feed?start=2030-06-03&days=7&location={world.LocationId}");
        Assert.Equal(2, week.GetProperty("appointments").GetArrayLength());

        var tooLong = await client.Http.GetAsync(new Uri("/app/diary/feed?start=2030-06-03&days=400", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, tooLong.StatusCode);
    }

    [Fact]
    public async Task Moves_and_resizes_are_rechecked_and_a_refusal_changes_nothing()
    {
        var world = await BookingWorld.CreateAsync(Services, "Diary Moves", Ct);
        var anna = await world.StaffAsync("Anna", Ct);
        var ben = await world.StaffAsync("Ben", Ct);
        var cut = await world.ServiceAsync("Cut", 60, Ct, staffIds: [anna, ben]);
        var alice = await world.CustomerAsync("Alice", Ct);
        var bob = await world.CustomerAsync("Bob", Ct);
        BookingResult first;
        using (var scope = Services.CreateScope())
        {
            var engine = BookingWorld.Engine(scope);
            first = await engine.CreateAsync(world.Request(BookingWorld.At(10), cut, alice, r => r with { StaffIds = [anna] }), Ct);
            await engine.CreateAsync(world.Request(BookingWorld.At(12), cut, bob, r => r with { StaffIds = [anna] }), Ct);
        }

        using var client = await SignInAsync(world);
        var token = await client.GetMetaTokenAsync("/app/diary");
        var version = Convert.ToBase64String(first.RowVersion);

        // Onto Bob's appointment: refused with the business's own words, and nothing moves.
        var clash = await PostAsync(client, token, $"/app/diary/appointments/{first.AppointmentId}/move",
            new() { ["rowVersion"] = version, ["date"] = "2030-06-03", ["time"] = "12:30", ["locationId"] = world.LocationId.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        Assert.True(clash.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.UnprocessableEntity, clash.StatusCode.ToString());
        var refusal = await clash.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.False(string.IsNullOrWhiteSpace(refusal.GetProperty("message").GetString()));
        Assert.Equal(BookingWorld.At(10), await StartAsync(world, first.AppointmentId));

        // Outside Anna's hours: refused with a reason.
        var late = await PostAsync(client, token, $"/app/diary/appointments/{first.AppointmentId}/move",
            new() { ["rowVersion"] = version, ["date"] = "2030-06-03", ["time"] = "16:30" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, late.StatusCode);
        Assert.Contains("not working", (await late.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("message").GetString(), StringComparison.Ordinal);

        // A good move, then a resize.
        var moved = await PostAsync(client, token, $"/app/diary/appointments/{first.AppointmentId}/move",
            new() { ["rowVersion"] = version, ["date"] = "2030-06-03", ["time"] = "14:00" });
        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        var movedVersion = (await moved.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("rowVersion").GetString()!;
        Assert.Equal(BookingWorld.At(14), await StartAsync(world, first.AppointmentId));

        // The old version is stale now.
        var stale = await PostAsync(client, token, $"/app/diary/appointments/{first.AppointmentId}/move",
            new() { ["rowVersion"] = version, ["date"] = "2030-06-03", ["time"] = "15:00" });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        var resized = await PostAsync(client, token, $"/app/diary/appointments/{first.AppointmentId}/move",
            new() { ["rowVersion"] = movedVersion, ["date"] = "2030-06-03", ["time"] = "14:00", ["duration"] = "90" });
        Assert.Equal(HttpStatusCode.OK, resized.StatusCode);
        var resizedVersion = (await resized.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("rowVersion").GetString()!;

        // Dragged to Ben's column: Ben takes it over.
        var toBen = await PostAsync(client, token, $"/app/diary/appointments/{first.AppointmentId}/move",
            new()
            {
                ["rowVersion"] = resizedVersion, ["date"] = "2030-06-03", ["time"] = "14:00", ["columnKind"] = "Staff",
                ["fromColumn"] = anna.ToString(System.Globalization.CultureInfo.InvariantCulture), ["toColumn"] = ben.ToString(System.Globalization.CultureInfo.InvariantCulture),
            });
        Assert.Equal(HttpStatusCode.OK, toBen.StatusCode);
        using (var scope = Services.CreateScope())
        {
            var stored = (await scope.ServiceProvider.GetRequiredService<IAppointmentRepository>().GetAsync(world.Owner.TenantId, first.AppointmentId, Ct))!;
            Assert.Equal(ben, stored.Staff.Single(s => s.IsActive).OwnerId);
            Assert.Equal(BookingWorld.At(15, 30), stored.Appointment.EndUtc);
        }
    }

    [Fact]
    public async Task Editor_creates_updates_and_cancels_through_the_engine()
    {
        var world = await BookingWorld.CreateAsync(Services, "Diary Editor", Ct);
        var anna = await world.StaffAsync("Anna", Ct);
        var cut = await world.ServiceAsync("Cut", 30, Ct, price: 25m, staffIds: [anna]);
        var alice = await world.CustomerAsync("Alice Diary", Ct);
        string Text(long value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

        using var client = await SignInAsync(world);
        var token = await client.GetMetaTokenAsync("/app/diary");

        var customers = await GetJsonAsync(client, "/app/diary/customers?q=Alice");
        Assert.Equal(alice, Assert.Single(customers.EnumerateArray()).GetProperty("id").GetInt64());

        var missing = await PostAsync(client, token, "/app/diary/appointments", new() { ["ServiceId"] = Text(cut), ["Date"] = "2030-06-03", ["Time"] = "11:00" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, missing.StatusCode);

        var created = await PostAsync(client, token, "/app/diary/appointments", new()
        {
            ["CustomerId"] = Text(alice), ["ServiceId"] = Text(cut), ["StaffId"] = "", ["Date"] = "2030-06-03", ["Time"] = "11:00", ["Notes"] = "Window seat",
        });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var saved = await created.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var id = saved.GetProperty("id").GetInt64();

        var details = await GetJsonAsync(client, $"/app/diary/appointments/{id}");
        Assert.Equal("11:00", details.GetProperty("time").GetString());
        Assert.Equal(anna, details.GetProperty("staffId").GetInt32());
        Assert.Equal("Window seat", details.GetProperty("notes").GetString());
        Assert.Contains("25", details.GetProperty("price").GetString(), StringComparison.Ordinal);
        Assert.Contains("Cancelled", details.GetProperty("nextStatuses").EnumerateArray().Select(s => s.GetString()));

        var updated = await PostAsync(client, token, $"/app/diary/appointments/{id}", new()
        {
            ["RowVersion"] = details.GetProperty("rowVersion").GetString()!, ["CustomerId"] = Text(alice), ["ServiceId"] = Text(cut),
            ["StaffId"] = Text(anna), ["Date"] = "2030-06-03", ["Time"] = "13:00", ["Status"] = "CheckedIn",
        });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        details = await GetJsonAsync(client, $"/app/diary/appointments/{id}");
        Assert.Equal("13:00", details.GetProperty("time").GetString());
        Assert.Equal("CheckedIn", details.GetProperty("status").GetString());

        var cancelled = await PostAsync(client, token, $"/app/diary/appointments/{id}/status",
            new() { ["status"] = "Cancelled", ["rowVersion"] = details.GetProperty("rowVersion").GetString()! });
        Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        Assert.Equal("Cancelled", (await GetJsonAsync(client, $"/app/diary/appointments/{id}")).GetProperty("status").GetString());

        // A cancelled appointment frees the time.
        var again = await PostAsync(client, token, "/app/diary/appointments", new()
        {
            ["CustomerId"] = Text(alice), ["ServiceId"] = Text(cut), ["Date"] = "2030-06-03", ["Time"] = "13:00",
        });
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
    }

    [Fact]
    public async Task Another_business_cannot_read_or_move_an_appointment()
    {
        var victim = await BookingWorld.CreateAsync(Services, "Diary Victim", Ct);
        var anna = await victim.StaffAsync("Anna", Ct);
        var cut = await victim.ServiceAsync("Cut", 30, Ct, staffIds: [anna]);
        var alice = await victim.CustomerAsync("Alice", Ct);
        BookingResult booked;
        using (var scope = Services.CreateScope())
        {
            booked = await BookingWorld.Engine(scope).CreateAsync(victim.Request(BookingWorld.At(10), cut, alice), Ct);
        }

        var attacker = await BookingWorld.CreateAsync(Services, "Diary Attacker", Ct);
        using var client = await SignInAsync(attacker);
        var token = await client.GetMetaTokenAsync("/app/diary");

        var read = await client.Http.GetAsync(new Uri($"/app/diary/appointments/{booked.AppointmentId}", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
        var move = await PostAsync(client, token, $"/app/diary/appointments/{booked.AppointmentId}/move",
            new() { ["rowVersion"] = Convert.ToBase64String(booked.RowVersion), ["date"] = "2030-06-03", ["time"] = "11:00" });
        Assert.Equal(HttpStatusCode.NotFound, move.StatusCode);
        var feed = await GetJsonAsync(client, "/app/diary/feed?start=2030-06-03&days=1");
        Assert.Equal(0, feed.GetProperty("appointments").GetArrayLength());
        Assert.Equal(BookingWorld.At(10), await StartAsync(victim, booked.AppointmentId));
    }

    // ------------------------------------------------------------------ Helpers

    private async Task<WebClient> SignInAsync(BookingWorld world)
    {
        var client = new WebClient(sql.Web);
        await client.LoginAsync(world.Owner.Email, world.Owner.Password);
        return client;
    }

    private async Task<(string Html, JsonElement Config)> DiaryPageAsync(BookingWorld world)
    {
        using var client = await SignInAsync(world);
        var html = await client.GetHtmlAsync("/app/diary");
        var json = ConfigJson().Match(html);
        Assert.True(json.Success, "No diary configuration on the page.");
        return (html, JsonDocument.Parse(json.Groups["json"].Value).RootElement.Clone());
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

    private async Task<DateTime> StartAsync(BookingWorld world, long appointmentId)
    {
        using var scope = Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<IAppointmentRepository>().GetAsync(world.Owner.TenantId, appointmentId, Ct))!.Appointment.StartUtc;
    }

    [GeneratedRegex("""<script type="application/json" id="kb-diary-config"[^>]*>(?<json>.*?)</script>""", RegexOptions.Singleline)]
    private static partial Regex ConfigJson();

    [GeneratedRegex("""<script type="module" src="/js/diary-page\.js[^"]*"></script>""")]
    private static partial Regex Script();

    [GeneratedRegex("""<div class="kb-diary" data-kb-diary>""")]
    private static partial Regex DiaryRoot();
}
