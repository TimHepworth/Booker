using System.Text.RegularExpressions;
using Booker.Application.Booking;
using Booker.Domain.Booking;
using Booker.IntegrationTests;
using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Booker.EndToEndTests;

/// <summary>
/// Phase 14 in a real browser: the new Private Music Rehearsal Rooms industry, added by configuration only, is listed
/// on the industries page, a musician books a room online for the hours they choose, and the owner sees the session
/// in the diary's room columns with its cleanup time. English/light and French/dark, desktop and phone, axe on
/// every page.
/// </summary>
public sealed class Phase14RehearsalRoomsTests(BrowserFixture app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateOnly Day => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, BookingClock.Zone("Europe/London"))).AddDays(8);

    [Theory]
    [InlineData("light", false)]
    [InlineData("dark", true)]
    public async Task A_band_books_a_rehearsal_room_online_and_the_owner_sees_it_in_the_room_diary(string theme, bool french)
    {
        var studio = await RehearsalStudio.CreateAsync(app.Services, Ct);
        var page = await app.NewPageAsync(theme);
        await page.SetViewportSizeAsync(1280, 900);

        // The industry is listed with the others, in its category.
        await page.GotoAsync("/industries");
        if (french)
        {
            await SwitchToFrenchAsync(page);
        }

        await Expect(page.Locator("html")).ToHaveAttributeAsync("data-bs-theme", theme);
        await Expect(page.Locator(".kb-industry-card")).ToHaveCountAsync(12);
        await Expect(page.Locator("#industry-studiocreative")).ToContainTextAsync(french ? "Salles de répétition" : "Music rehearsal rooms");
        await AssertAccessibleAsync(page);

        // Booking page: booking type, room, length, time, details, review.
        await page.GotoAsync($"/book/{studio.Slug}");
        await Expect(page.Locator("[data-kb-step=Service]")).ToBeVisibleAsync();
        await AssertAccessibleAsync(page);
        await page.Locator("[data-kb-option]").First.ClickAsync();

        await Expect(page.Locator("[data-kb-step=Resource]")).ToBeVisibleAsync();
        await Expect(page.Locator("h1")).ToContainTextAsync(new Regex(french ? "salle" : "room", RegexOptions.IgnoreCase));
        // "Any room", then each room with how many it holds.
        await Expect(page.Locator("[data-kb-option]")).ToHaveCountAsync(4);
        await Expect(page.Locator("[data-kb-option]", new() { HasText = "Large" })).ToContainTextAsync("10");
        await AssertAccessibleAsync(page);
        await page.Locator("[data-kb-option]", new() { HasText = "Large" }).ClickAsync();

        await Expect(page.Locator("[data-kb-step=Duration]")).ToBeVisibleAsync();
        // One to eight hours in half-hour steps.
        await Expect(page.Locator("[data-kb-option]")).ToHaveCountAsync(15);
        await AssertAccessibleAsync(page);
        await page.Locator("[data-kb-option]").Nth(3).ClickAsync(); // 2 h 30

        await Expect(page.Locator("[data-kb-step=Time]")).ToBeVisibleAsync();
        for (var i = 0; i < 4 && await page.Locator("[data-kb-time]").CountAsync() == 0; i++)
        {
            await page.Locator("[data-kb-next-dates]").ClickAsync();
        }

        await AssertAccessibleAsync(page);
        await page.Locator("[data-kb-time]").First.ClickAsync();

        await Expect(page.Locator("[data-kb-step=Details]")).ToBeVisibleAsync();
        await Expect(page.Locator("[data-kb-field=Musicians] label")).ToContainTextAsync(french ? "Nombre de musiciens" : "Number of musicians");
        await AssertAccessibleAsync(page);
        await page.Locator("#Details_Name").FillAsync("Jo");
        await page.Locator("#Details_Email").FillAsync($"jo-{theme}@example.test");
        await page.Locator("[data-kb-field=BandName] input").FillAsync("Jo and the Jets");
        await page.Locator("[data-kb-field=Musicians] input").FillAsync("7");
        await page.Locator("main form[method=post] button[type=submit]").ClickAsync();

        // Two and a half hours in the large room at 40 an hour, rounded up to three hours.
        await Expect(page.Locator("[data-kb-review]")).ToBeVisibleAsync();
        await Expect(page.Locator("[data-kb-price]")).ToContainTextAsync("120");
        await AssertAccessibleAsync(page);
        await page.Locator("#Details_Agree").CheckAsync();
        await page.Locator("[data-kb-confirm]").ClickAsync();
        await Expect(page.Locator("[data-kb-booked]")).ToBeVisibleAsync();
        await AssertAccessibleAsync(page);

        await page.SetViewportSizeAsync(390, 844);
        Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth"));
        await AssertAccessibleAsync(page);

        // Test-only lookup of the one appointment the business now has.
        long appointmentId;
        await using (var connection = await app.OpenAdminAsync())
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT AppointmentId FROM dbo.KB_Appointments WHERE TenantId = @TenantId";
            command.Parameters.AddWithValue("@TenantId", studio.TenantId);
            appointmentId = Convert.ToInt64(await command.ExecuteScalarAsync(Ct), System.Globalization.CultureInfo.InvariantCulture);
        }

        AppointmentDetails booked;
        using (var scope = app.Services.CreateScope())
        {
            booked = (await scope.ServiceProvider.GetRequiredService<IAppointmentRepository>().GetAsync(studio.TenantId, appointmentId, Ct))!;
        }

        Assert.Equal(120m, booked.Appointment.PriceAmount);
        Assert.Equal(studio.LargeRoom, Assert.Single(booked.Resources).OwnerId);

        // The owner's diary has a column per room; the session sits in the large room with its cleanup after it.
        await page.SetViewportSizeAsync(1280, 900);
        await LogInAsync(page, studio.World.Owner.Email);
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(booked.Appointment.StartUtc, BookingClock.Zone("Europe/London")));
        await page.GotoAsync($"/app/diary?view=Day&date={date:yyyy-MM-dd}");
        await Expect(page.Locator(".kb-diary-colhead")).ToHaveTextAsync(["Small", "Medium", "Large"]);
        await Expect(page.Locator("[data-kb-diary-columns=Resource]")).ToHaveTextAsync(french ? "Salles" : "Rooms");
        var appointment = page.Locator($"[data-kb-col='r{studio.LargeRoom}'] [data-kb-appt='{booked.Appointment.AppointmentId}']");
        await Expect(appointment).ToContainTextAsync("Jo");
        await Expect(appointment).ToHaveAttributeAsync("aria-label", new Regex("Large"));
        await Expect(page.Locator($"[data-kb-col='r{studio.LargeRoom}'] .kb-diary-buffer")).ToHaveCountAsync(1);
        await AssertAccessibleAsync(page);
    }

    private static async Task SwitchToFrenchAsync(IPage page)
    {
        await page.Locator("button[aria-label] .bi-translate").ClickAsync();
        await page.Locator("button[lang=fr-FR]").ClickAsync();
        await Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "fr-FR");
    }

    private static async Task LogInAsync(IPage page, string email)
    {
        await page.GotoAsync("/login");
        await page.Locator("#Email").FillAsync(email);
        await page.Locator("#Password").FillAsync(TestData.Password);
        await page.Locator("form[action='/login'] button[type=submit]").ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/app$"));
    }

    private static async Task AssertAccessibleAsync(IPage page)
    {
        var results = await page.RunAxe(new AxeRunOptions { RunOnly = new RunOnlyOptions { Type = "tag", Values = ["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa"] } });
        var serious = results.Violations.Where(v => v.Impact is "serious" or "critical").ToList();
        Assert.True(serious.Count == 0, page.Url + "\n" + string.Join('\n', serious.Select(v => $"{v.Id}: {v.Help} — {string.Join(", ", v.Nodes.Take(3).Select(n => n.Html + " " + string.Join(";", n.Any.Select(c => c.Message))))}")));
    }
}
