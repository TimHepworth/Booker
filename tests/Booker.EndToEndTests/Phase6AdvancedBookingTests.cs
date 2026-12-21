using System.Globalization;
using System.Text.RegularExpressions;
using Booker.Application.Configuration;
using Booker.IntegrationTests;
using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Booker.EndToEndTests;

/// <summary>
/// Phase 6 in a real browser: a tutor books a weekly series from the diary editor (the chosen date's weekday is
/// ticked for them), opens an occurrence to see the series and its package, and cancels this and the following
/// lessons; the editor's new parts have no serious axe findings in either theme.
/// </summary>
public sealed class Phase6AdvancedBookingTests(BrowserFixture app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    public async Task A_tutor_books_and_cancels_a_weekly_series_from_the_diary(string theme)
    {
        var world = await BookingWorld.CreateAsync(app.Services, "Series " + theme, Ct);
        using (var setup = app.Services.CreateScope())
        {
            await setup.ServiceProvider.GetRequiredService<TenantConfigurationService>().ApplyIndustryAsync(world.Owner.TenantId, world.Owner.UserId, 602, Ct);
        }

        var tutor = await world.StaffAsync("Tess", Ct, 8, 20);
        var maths = await world.ServiceAsync("Maths", 60, Ct, staffIds: [tutor]);
        await world.CustomerAsync("Pia Pupil", Ct);

        // A Wednesday a little ahead, so the series falls inside the template's horizon.
        var date = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(8);
        while (date.DayOfWeek != DayOfWeek.Wednesday)
        {
            date = date.AddDays(1);
        }

        var iso = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var page = await app.NewPageAsync(theme);
        await page.SetViewportSizeAsync(1280, 900);
        await page.GotoAsync("/login");
        await page.Locator("#Email").FillAsync(world.Owner.Email);
        await page.Locator("#Password").FillAsync(TestData.Password);
        await page.Locator("form[action='/login'] button[type=submit]").ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/app$"));
        await page.RunAndWaitForResponseAsync(() => page.GotoAsync($"/app/diary?view=Day&date={iso}"), r => r.Url.Contains("/app/diary/feed", StringComparison.Ordinal));
        await Expect(page.Locator(".kb-diary-colhead")).ToHaveTextAsync(["Tess"]);

        await page.Locator("[data-kb-diary-new]").ClickAsync();
        var editor = page.Locator("[data-kb-diary-editor]");
        await Expect(editor).ToBeVisibleAsync();
        await editor.Locator("[name=Time]").FillAsync("16:00");
        await editor.Locator("[data-kb-customer-search]").FillAsync("Pia");
        await editor.Locator("[data-kb-customer]").First.ClickAsync();
        await editor.Locator("[name=ServiceId]").SelectOptionAsync(maths.ToString(CultureInfo.InvariantCulture));
        await editor.Locator("[name=StaffId]").SelectOptionAsync(tutor.ToString(CultureInfo.InvariantCulture));

        // Repeat weekly: the day buttons appear with Wednesday already chosen.
        var repeat = editor.Locator("[data-kb-repeat]");
        await Expect(repeat).ToBeVisibleAsync();
        await Expect(repeat.Locator("[data-kb-repeat-weekdays]")).ToBeHiddenAsync();
        await repeat.Locator("[name=RepeatFrequency]").SelectOptionAsync("Weekly");
        await Expect(repeat.Locator("[data-kb-repeat-weekdays]")).ToBeVisibleAsync();
        await Expect(repeat.Locator("input[name=RepeatWeekdays][value='4']")).ToBeCheckedAsync();
        await repeat.Locator("[name=RepeatCount]").FillAsync("3");
        await AssertAccessibleAsync(page, editor);

        await editor.Locator("[data-kb-editor-save]").ClickAsync();
        await Expect(editor).ToBeHiddenAsync();
        var toast = page.Locator(".toast-container[data-kb-js] .toast-body").Last;
        await Expect(toast).ToContainTextAsync("Booked 3 in the series.");
        var block = page.Locator(".kb-appt", new() { HasText = "Pia Pupil" });
        await Expect(block.Locator(".bi-arrow-repeat")).ToBeVisibleAsync();

        // Opening it shows the series and offers "this and following"; repeat is not offered for an existing booking.
        await block.ClickAsync();
        await Expect(editor).ToBeVisibleAsync();
        await Expect(editor.Locator("[data-kb-repeat]")).ToBeHiddenAsync();
        await Expect(editor.Locator("[data-kb-scope]")).ToBeVisibleAsync();
        var extras = editor.Locator("[data-kb-editor-extras]");
        await Expect(extras).ToContainTextAsync("3 of up to 3 booked so far");
        await AssertAccessibleAsync(page, editor);

        await editor.Locator("#kb-scope-following").CheckAsync();
        await editor.Locator("[data-kb-editor-cancel]").ClickAsync();
        await editor.Locator("[data-kb-editor-confirm-yes]").ClickAsync();
        await Expect(editor).ToBeHiddenAsync();
        await Expect(toast).ToContainTextAsync("This and the following dates are cancelled.");

        // The next week's lesson is cancelled too, so it has left the diary.
        var nextWeek = date.AddDays(7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        await page.RunAndWaitForResponseAsync(() => page.GotoAsync($"/app/diary?view=Day&date={nextWeek}"), r => r.Url.Contains("/app/diary/feed", StringComparison.Ordinal));
        await Expect(page.Locator("[data-kb-diary-date]")).ToHaveValueAsync(nextWeek);
        await Expect(page.Locator(".kb-appt", new() { HasText = "Pia Pupil" })).ToHaveCountAsync(0);
    }

    private static async Task AssertAccessibleAsync(IPage page, ILocator editor)
    {
        // Wait for the panel's slide-in to finish, so contrast is measured on the settled page.
        await Expect(editor).Not.ToHaveClassAsync(new Regex(@"\bshowing\b"));
        await page.WaitForFunctionAsync("() => document.getAnimations().every((a) => a.playState !== 'running')");
        var results = await page.RunAxe(new AxeRunOptions { RunOnly = new RunOnlyOptions { Type = "tag", Values = ["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa"] } });
        var serious = results.Violations.Where(v => v.Impact is "serious" or "critical").ToList();
        Assert.True(serious.Count == 0, string.Join('\n', serious.Select(v => $"{v.Id}: {v.Help} — {string.Join(", ", v.Nodes.Take(3).Select(n => n.Html + " " + string.Join(";", n.Any.Select(c => c.Message))))}")));
    }
}
