using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Booker.EndToEndTests;

/// <summary>
/// Phase 7 in a real browser: the public industries page lists all 12 categories with their industries, in English
/// and French, in light and dark themes, on a desktop and a phone, with no serious axe findings.
/// </summary>
public sealed class Phase7IndustriesTests(BrowserFixture app)
{
    [Theory]
    [InlineData("light", false)]
    [InlineData("dark", true)]
    public async Task Industries_page_lists_every_category_and_reads_well_in_both_languages_and_themes(string theme, bool french)
    {
        var page = await app.NewPageAsync(theme);
        await page.SetViewportSizeAsync(1280, 900);
        await page.GotoAsync("/");
        await page.Locator("header a[href='/industries']").ClickAsync();
        await Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/industries$"));

        if (french)
        {
            await page.Locator("button[aria-label] .bi-translate").ClickAsync();
            await page.Locator("button[lang=fr-FR]").ClickAsync();
            await Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "fr-FR");
        }

        await Expect(page.Locator("html")).ToHaveAttributeAsync("data-bs-theme", theme);
        await Expect(page.Locator(".kb-industry-card")).ToHaveCountAsync(12);
        await Expect(page.Locator("#industry-healthcareclinical")).ToContainTextAsync(french ? "Kinésithérapeutes" : "Physiotherapists");
        await Expect(page.Locator("#industry-mobileonsite")).ToContainTextAsync(french ? "Temps de trajet entre les rendez-vous" : "Travel time between appointments");
        await Expect(page.Locator("#industry-workshoprepairs")).ToContainTextAsync(french ? "Interventions" : "Jobs");
        Assert.True(await page.Locator(".kb-industry-badge").CountAsync() >= 56);

        await AssertAccessibleAsync(page);

        // On a phone the cards stack and nothing scrolls sideways.
        await page.SetViewportSizeAsync(390, 844);
        await Expect(page.Locator(".kb-industry-card").First).ToBeVisibleAsync();
        Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth"));
        await AssertAccessibleAsync(page);
    }

    private static async Task AssertAccessibleAsync(IPage page)
    {
        var results = await page.RunAxe(new AxeRunOptions { RunOnly = new RunOnlyOptions { Type = "tag", Values = ["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa"] } });
        var serious = results.Violations.Where(v => v.Impact is "serious" or "critical").ToList();
        Assert.True(serious.Count == 0, string.Join('\n', serious.Select(v => $"{v.Id}: {v.Help} — {string.Join(", ", v.Nodes.Take(3).Select(n => n.Html + " " + string.Join(";", n.Any.Select(c => c.Message))))}")));
    }
}
