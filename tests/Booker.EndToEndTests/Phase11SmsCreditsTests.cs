using System.Text.RegularExpressions;
using Booker.Application.Payments;
using Booker.Application.Sms;
using Booker.IntegrationTests;
using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Booker.EndToEndTests;

/// <summary>
/// Phase 11 in a real browser: an owner buys SMS credits. Stripe's page is a routed placeholder (the API is the
/// in-memory FakeStripe); the return page waits, polls and shows the credits once the webhook has added them. Light
/// and dark, English and French, phone width, no serious axe findings.
/// </summary>
public sealed class Phase11SmsCreditsTests(BrowserFixture app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private FakeStripe Stripe => app.Services.GetRequiredService<FakeStripe>();

    [Theory]
    [InlineData("light", false)]
    [InlineData("dark", true)]
    public async Task An_owner_buys_sms_credits_and_sees_them_once_stripe_confirms(string theme, bool french)
    {
        var owner = await TestData.CreateOwnerAsync(app.Services, "Sms Browser " + theme, planCode: null);
        var page = await app.NewPageAsync(theme);
        await page.RouteAsync(new Regex("^https://checkout\\.stripe\\.com/"), route =>
            route.FulfillAsync(new RouteFulfillOptions { ContentType = "text/html", Body = "<!doctype html><html lang=en><title>Stripe</title><main><h1 data-stripe-placeholder>Stripe</h1></main></html>" }));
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

        await page.Locator("[data-kb-nav=sms]").ClickAsync();
        await Expect(page.Locator("[data-kb-sms-available='0']")).ToBeVisibleAsync();
        await Expect(page.Locator("[data-kb-sms-package]")).ToHaveCountAsync(6);
        await Expect(page.Locator("[data-kb-sms-package=Sms250] [data-kb-sms-recommended]")).ToBeVisibleAsync();
        await AssertAccessibleAsync(page);

        await page.Locator("[data-kb-sms-buy=Sms250]").ClickAsync();
        await Expect(page.Locator("[data-stripe-placeholder]")).ToBeVisibleAsync();
        var sessionId = new Uri(page.Url).Segments[^1];
        var request = Stripe.CreditCheckouts[sessionId];

        await page.GotoAsync(request.SuccessUrl.PathAndQuery);
        await Expect(page.Locator("[data-kb-sms-waiting]")).ToBeVisibleAsync();
        await AssertAccessibleAsync(page);
        Stripe.PayCredits(sessionId, 12.50m);
        await DeliverAsync(FakeStripe.Event("checkout.session.completed", "checkout.session", sessionId));
        await Expect(page.Locator("[data-kb-sms-done]")).ToBeVisibleAsync(new() { Timeout = 15000 }); // the page polled and reloaded
        await Expect(page.Locator("[data-kb-sms-available='250']")).ToBeVisibleAsync();
        await Expect(page.Locator("[data-kb-sms-entry=Purchase]")).ToHaveCountAsync(1);

        // A message held and sent shows in the history too.
        using (var scope = app.Services.CreateScope())
        {
            var wallet = scope.ServiceProvider.GetRequiredService<SmsWalletService>();
            await wallet.ReserveAsync(owner.TenantId, "e2e-" + theme, 2, Ct);
            await wallet.ConsumeAsync(owner.TenantId, "e2e-" + theme, Ct);
        }

        await page.ReloadAsync();
        await Expect(page.Locator("[data-kb-sms-available='248']")).ToBeVisibleAsync();
        await AssertAccessibleAsync(page);
        await page.SetViewportSizeAsync(390, 844);
        Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth"), page.Url + " scrolls sideways");
    }

    private async Task DeliverAsync(string payload)
    {
        using var scope = app.Services.CreateScope();
        var processor = scope.ServiceProvider.GetRequiredService<StripeWebhookProcessor>();
        await processor.ReceiveAsync(payload, FakeStripe.Sign(payload, FakeStripe.PlatformSecret), StripeEndpoint.Platform, Ct);
        while (await processor.ProcessPendingAsync(cancellationToken: Ct) > 0)
        {
        }
    }

    private static async Task AssertAccessibleAsync(IPage page)
    {
        var results = await page.RunAxe(new AxeRunOptions { RunOnly = new RunOnlyOptions { Type = "tag", Values = ["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa"] } });
        var serious = results.Violations.Where(v => v.Impact is "serious" or "critical").ToList();
        Assert.True(serious.Count == 0, page.Url + "\n" + string.Join('\n', serious.Select(v => $"{v.Id}: {v.Help} — {string.Join(", ", v.Nodes.Take(3).Select(n => n.Html + " " + string.Join(";", n.Any.Select(c => c.Message))))}")));
    }
}
