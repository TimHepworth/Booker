using Booker.IntegrationTests;
using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Booker.EndToEndTests;

/// <summary>
/// Phase 8 in a real browser: a customer books a business online from its booking page, step by step, then opens
/// the manage link and cancels, in English and French, light and dark, on a desktop and a phone, with no serious
/// axe findings on any step.
/// </summary>
public sealed class Phase8PublicBookingTests(BrowserFixture app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("Hairdressers", "light", false)]
    [InlineData("Photographers", "dark", true)]
    public async Task A_customer_books_online_and_cancels_with_the_manage_link(string industry, string theme, bool french)
    {
        var business = await PublicBusinessSetup.CreateAsync(app.Services, industry, Ct);
        var page = await app.NewPageAsync(theme);
        await page.SetViewportSizeAsync(1280, 900);
        await page.GotoAsync($"/book/{business.Slug}");
        await Expect(page.Locator("html")).ToHaveAttributeAsync("data-bs-theme", theme);

        if (french)
        {
            await page.Locator("button[aria-label] .bi-translate").ClickAsync();
            await page.Locator("button[lang=fr-FR]").ClickAsync();
            await Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "fr-FR");
        }

        await Expect(page.Locator("[data-kb-step=Service]")).ToBeVisibleAsync();
        await AssertAccessibleAsync(page);

        // Click through each step the template asks for: the first choice, and the latest time offered.
        for (var i = 0; i < 8 && await page.Locator("[data-kb-step=Details]").CountAsync() == 0; i++)
        {
            var times = page.Locator("[data-kb-time]");
            if (await times.CountAsync() > 0)
            {
                await AssertAccessibleAsync(page);
                await times.Last.ClickAsync();
            }
            else
            {
                await page.Locator("[data-kb-option]").First.ClickAsync();
            }

            await page.WaitForLoadStateAsync();
        }

        await Expect(page.Locator("[data-kb-step=Details]")).ToBeVisibleAsync();
        // The honeypot field is off-screen and hidden from assistive technology.
        await Expect(page.Locator(".kb-hp")).ToHaveAttributeAsync("aria-hidden", "true");
        Assert.True(await page.Locator("#Details_Website").EvaluateAsync<bool>("e => e.getBoundingClientRect().right <= 0"));
        await AssertAccessibleAsync(page);
        await page.Locator("#Details_Name").FillAsync("Morgan");
        await page.Locator("#Details_Email").FillAsync($"morgan-{theme}@example.test");
        await page.Locator("main form[method=post] button[type=submit]").ClickAsync();

        await Expect(page.Locator("[data-kb-review]")).ToBeVisibleAsync();
        await Expect(page.Locator("[data-kb-price]")).Not.ToBeEmptyAsync();
        await Expect(page.Locator("main")).ToContainTextAsync(french ? "Vérifiez et confirmez" : "Check and confirm");
        await AssertAccessibleAsync(page);
        await page.Locator("#Details_Agree").CheckAsync();
        await page.Locator("[data-kb-confirm]").ClickAsync();

        await Expect(page.Locator("[data-kb-booked]")).ToBeVisibleAsync();
        await Expect(page.Locator("[data-kb-reference]")).Not.ToBeEmptyAsync();
        var manageUrl = await page.Locator("[data-kb-manage-url]").InputValueAsync();
        Assert.Contains($"/book/{business.Slug}/booking/", manageUrl, StringComparison.Ordinal);
        await AssertAccessibleAsync(page);

        // On a phone the page stacks and nothing scrolls sideways.
        await page.SetViewportSizeAsync(390, 844);
        Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth"));
        await AssertAccessibleAsync(page);

        // The manage link works on its own, and cancels within the business's notice.
        await page.GotoAsync(new Uri(manageUrl).PathAndQuery);
        await page.Locator("[data-kb-cancel]").ClickAsync();
        await Expect(page.Locator("[data-kb-cancelled]")).ToBeVisibleAsync();
        await Expect(page.Locator("[data-kb-cancel]")).ToHaveCountAsync(0);
        await AssertAccessibleAsync(page);
    }

    private static async Task AssertAccessibleAsync(IPage page)
    {
        var results = await page.RunAxe(new AxeRunOptions { RunOnly = new RunOnlyOptions { Type = "tag", Values = ["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa"] } });
        var serious = results.Violations.Where(v => v.Impact is "serious" or "critical").ToList();
        Assert.True(serious.Count == 0, page.Url + "\n" + string.Join('\n', serious.Select(v => $"{v.Id}: {v.Help} — {string.Join(", ", v.Nodes.Take(3).Select(n => n.Html + " " + string.Join(";", n.Any.Select(c => c.Message))))}")));
    }
}
