using System.Text.RegularExpressions;
using Booker.Application.Entitlements;
using Booker.IntegrationTests;
using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Booker.EndToEndTests;

/// <summary>
/// Phase 9 in a real browser: the public pricing page and a business's plan and usage page, in English and French,
/// light and dark, on a desktop and a phone, with no serious axe findings.
/// </summary>
public sealed class Phase9PlansTests(BrowserFixture app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("light", false)]
    [InlineData("dark", true)]
    public async Task Visitors_compare_plans_and_a_free_business_sees_its_usage(string theme, bool french)
    {
        var page = await app.NewPageAsync(theme);
        await page.SetViewportSizeAsync(1280, 900);
        await page.GotoAsync("/");
        await Expect(page.Locator("html")).ToHaveAttributeAsync("data-bs-theme", theme);
        if (french)
        {
            await page.Locator("button[aria-label] .bi-translate").First.ClickAsync();
            await page.Locator("button[lang=fr-FR]").First.ClickAsync();
            await Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "fr-FR");
        }

        // Pricing, monthly then annual.
        await page.GotoAsync("/pricing");
        await Expect(page.Locator("[data-kb-plan-card]")).ToHaveCountAsync(3);
        await Expect(page.Locator("[data-kb-plan-card=Standard] [data-kb-recommended]")).ToBeVisibleAsync();
        await AssertAccessibleAsync(page);
        await page.Locator("[data-kb-interval=Year]").ClickAsync();
        await Expect(page.Locator("[data-kb-saving]")).ToHaveCountAsync(2);
        await AssertAccessibleAsync(page);
        await page.SetViewportSizeAsync(390, 844);
        await AssertNoSidewaysScrollAsync(page);
        await AssertAccessibleAsync(page);

        // A business on the free plan.
        await page.SetViewportSizeAsync(1280, 900);
        var owner = await TestData.CreateOwnerAsync(app.Services, "Plan Page " + theme, planCode: null);
        await page.GotoAsync("/login");
        await page.Locator("#Email").FillAsync(owner.Email);
        await page.Locator("#Password").FillAsync(TestData.Password);
        await page.Locator("form[action='/login'] button[type=submit]").ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/app"));

        await page.GotoAsync("/app/plan");
        await Expect(page.Locator("[data-kb-plan=Free]")).ToBeVisibleAsync();
        await Expect(page.Locator("[data-kb-usage=MonthlyAppointments] [data-kb-usage-value]")).ToContainTextAsync("50");
        await Expect(page.Locator("[data-kb-feature=AllDiaryViews]")).ToBeVisibleAsync();
        await AssertAccessibleAsync(page);

        // After a downgrade with too many staff, the page says what changed.
        using (var scope = app.Services.CreateScope())
        {
            var subscriptions = scope.ServiceProvider.GetRequiredService<SubscriptionService>();
            await subscriptions.SaveOverrideAsync(new EntitlementOverride(owner.TenantId, FeatureKeys.MaximumStaff, null, 0, "Test"), Ct);
        }

        await page.GotoAsync("/app/staff");
        await Expect(page.Locator("[data-kb-limit-hint]")).ToBeVisibleAsync();
        await AssertAccessibleAsync(page);

        await page.SetViewportSizeAsync(390, 844);
        await page.GotoAsync("/app/plan");
        await AssertNoSidewaysScrollAsync(page);
        await AssertAccessibleAsync(page);
    }

    private static async Task AssertNoSidewaysScrollAsync(IPage page) =>
        Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth"), page.Url + " scrolls sideways");

    private static async Task AssertAccessibleAsync(IPage page)
    {
        var results = await page.RunAxe(new AxeRunOptions { RunOnly = new RunOnlyOptions { Type = "tag", Values = ["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa"] } });
        var serious = results.Violations.Where(v => v.Impact is "serious" or "critical").ToList();
        Assert.True(serious.Count == 0, page.Url + "\n" + string.Join('\n', serious.Select(v => $"{v.Id}: {v.Help} — {string.Join(", ", v.Nodes.Take(3).Select(n => n.Html + " " + string.Join(";", n.Any.Select(c => c.Message))))}")));
    }
}
