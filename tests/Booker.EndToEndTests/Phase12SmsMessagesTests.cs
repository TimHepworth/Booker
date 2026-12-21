using System.Text.RegularExpressions;
using Booker.IntegrationTests;
using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Booker.EndToEndTests;

/// <summary>
/// Phase 12 in a real browser: an owner switches SMS reminders on, edits a message and watches the live preview
/// count characters, encoding and credits; the dashboard warns about the empty balance. Light and dark, English and
/// French, phone width, no serious axe findings.
/// </summary>
public sealed class Phase12SmsMessagesTests(BrowserFixture app)
{
    [Theory]
    [InlineData("light", false)]
    [InlineData("dark", true)]
    public async Task An_owner_sets_up_sms_messages_with_a_live_preview(string theme, bool french)
    {
        var owner = await TestData.CreateOwnerAsync(app.Services, "Sms Messages " + theme, planCode: null);
        var page = await app.NewPageAsync(theme);
        await page.SetViewportSizeAsync(1280, 900);
        await page.GotoAsync("/login");
        if (french)
        {
            await page.Locator("button[aria-label] .bi-translate").First.ClickAsync();
            await page.Locator("button[lang=fr-FR]").First.ClickAsync();
            await Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "fr-FR");
        }

        await page.Locator("#Email").FillAsync(owner.Email);
        await page.Locator("#Password").FillAsync(owner.Password);
        await page.Locator("form[action='/login'] button[type=submit]").ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/app"));
        await Expect(page.Locator("[data-kb-sms-low-balance]")).ToHaveCountAsync(0);

        await page.Locator("[data-kb-nav=sms-settings]").ClickAsync();
        await Expect(page.Locator("[data-kb-sms-rule]")).ToHaveCountAsync(2);
        await AssertAccessibleAsync(page);

        await page.Locator("[data-kb-sms-kind=reminders]").CheckAsync();
        await page.Locator("[data-kb-sms-save]").ClickAsync();
        await Expect(page.Locator("[data-kb-sms-kind=reminders]")).ToBeCheckedAsync();
        await Expect(page.Locator("[data-kb-sms-low-balance='0']")).ToBeVisibleAsync();

        // Typing an emoji switches the message to Unicode, live.
        var card = page.Locator("[data-kb-sms-template=Reminder][data-kb-sms-culture=en-GB]");
        var stats = card.Locator("[data-kb-sms-preview-stats]");
        await Expect(stats).ToHaveAttributeAsync("data-kb-sms-encoding", "Gsm7");
        await Expect(card.Locator("textarea[data-kb-sms-preview-ready]")).ToHaveCountAsync(1); // the script is listening
        await card.Locator("textarea").FillAsync("See you {Date} at {Time} 🙂");
        await Expect(stats).ToHaveAttributeAsync("data-kb-sms-encoding", "Ucs2");
        await Expect(card.Locator("[data-kb-sms-preview-text]")).ToContainTextAsync("See you");
        await Expect(card.Locator("[data-kb-sms-non-gsm]")).ToBeVisibleAsync();
        await card.Locator("textarea").FillAsync(new string('a', 200));
        await Expect(stats).ToHaveAttributeAsync("data-kb-sms-segments", "2");
        await AssertAccessibleAsync(page);

        await page.Locator("[data-kb-nav=sms-settings]").ClickAsync();
        await Expect(page.Locator("[data-kb-sms-low-balance='0']")).ToBeVisibleAsync();
        await page.SetViewportSizeAsync(390, 844);
        Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth"), page.Url + " scrolls sideways");

        await page.SetViewportSizeAsync(1280, 900);
        await page.GotoAsync("/app");
        await Expect(page.Locator("[data-kb-sms-low-balance='0']")).ToBeVisibleAsync();
        await AssertAccessibleAsync(page);
    }

    private static async Task AssertAccessibleAsync(IPage page)
    {
        var results = await page.RunAxe(new AxeRunOptions { RunOnly = new RunOnlyOptions { Type = "tag", Values = ["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa"] } });
        var serious = results.Violations.Where(v => v.Impact is "serious" or "critical").ToList();
        Assert.True(serious.Count == 0, page.Url + "\n" + string.Join('\n', serious.Select(v => $"{v.Id}: {v.Help} — {string.Join(", ", v.Nodes.Take(3).Select(n => n.Html + " " + string.Join(";", n.Any.Select(c => c.Message))))}")));
    }
}
