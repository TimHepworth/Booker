using System.Text.RegularExpressions;
using Booker.Application.Configuration;
using Booker.Application.Payments;
using Booker.IntegrationTests;
using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Booker.EndToEndTests;

/// <summary>
/// Phase 10 in a real browser: the billing and payments screens, and a customer paying a deposit. Stripe's own pages
/// are stood in for by a routed placeholder (the API is the in-memory FakeStripe); the return page waits, polls, and
/// moves on by itself once the webhook has confirmed the booking. Light and dark, English and French, no serious
/// axe findings.
/// </summary>
public sealed class Phase10StripeTests(BrowserFixture app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private FakeStripe Stripe => app.Services.GetRequiredService<FakeStripe>();

    [Theory]
    [InlineData("light", false)]
    [InlineData("dark", true)]
    public async Task An_owner_manages_billing_and_payments_and_a_customer_pays_a_deposit(string theme, bool french)
    {
        var business = await PublicBusinessSetup.CreateAsync(app.Services, "Tailors", Ct);
        var page = await app.NewPageAsync(theme);
        await page.RouteAsync(new Regex("^https://(checkout|billing|connect)\\.stripe\\.com/"), route =>
            route.FulfillAsync(new RouteFulfillOptions { ContentType = "text/html", Body = "<!doctype html><html lang=en><title>Stripe</title><main><h1 data-stripe-placeholder>Stripe</h1></main></html>" }));
        await page.SetViewportSizeAsync(1280, 900);
        await page.GotoAsync("/login");
        if (french)
        {
            await page.Locator("button[aria-label] .bi-translate").First.ClickAsync();
            await page.Locator("button[lang=fr-FR]").First.ClickAsync();
            await Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "fr-FR");
        }

        await page.Locator("#Email").FillAsync(business.Owner!.Email);
        await page.Locator("#Password").FillAsync(TestData.Password);
        await page.Locator("form[action='/login'] button[type=submit]").ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/app"));

        // Billing: plans to buy, then, once Stripe has confirmed a subscription, the portal and the invoices.
        await page.Locator("[data-kb-nav=billing]").ClickAsync();
        await Expect(page.Locator("[data-kb-billing-plan]")).ToHaveCountAsync(2);
        await AssertAccessibleAsync(page);
        await page.Locator("[data-kb-billing-buy=Standard-Year]").ClickAsync();
        await Expect(page.Locator("[data-stripe-placeholder]")).ToBeVisibleAsync();
        var sessionId = new Uri(page.Url).Segments[^1];

        await page.GotoAsync("/app/billing?checkout=success");
        await Expect(page.Locator("[data-kb-billing-waiting]")).ToBeVisibleAsync();
        await AssertAccessibleAsync(page);
        var subscription = Stripe.CompleteSubscriptionCheckout(sessionId);
        await DeliverAsync(StripeEndpoint.Platform, FakeStripe.Event("checkout.session.completed", "checkout.session", sessionId));
        var invoice = Stripe.SetInvoice(subscription.CustomerId, "paid", 59.99m);
        await DeliverAsync(StripeEndpoint.Platform, FakeStripe.Event("invoice.paid", "invoice", invoice.Id));
        await Expect(page.Locator("[data-kb-billing-done]")).ToBeVisibleAsync(new() { Timeout = 15000 }); // the page polled and reloaded
        await Expect(page.Locator("[data-kb-plan=Standard]")).ToBeVisibleAsync();
        await Expect(page.Locator($"[data-kb-invoice='{invoice.Id}']")).ToBeVisibleAsync();
        await Expect(page.Locator("[data-kb-billing-portal]")).ToBeVisibleAsync();
        await AssertAccessibleAsync(page);

        // Payments: connect Stripe, choose a 20% deposit.
        await page.Locator("[data-kb-nav=payments]").ClickAsync();
        await Expect(page.Locator("[data-kb-connect-state=None]")).ToBeVisibleAsync();
        await AssertAccessibleAsync(page);
        await page.Locator("[data-kb-connect-start]").ClickAsync();
        await Expect(page.Locator("[data-stripe-placeholder]")).ToBeVisibleAsync();
        var accountId = new Uri(page.Url).Segments[^1];
        Stripe.MakeReady(accountId);
        await page.GotoAsync("/app/payments/connect/return");
        await Expect(page.Locator("[data-kb-connect-state=Ready]")).ToBeVisibleAsync();
        await page.Locator("#kb-deposit-mode").SelectOptionAsync("Percent");
        await page.Locator("#kb-deposit-value").FillAsync("20");
        await page.Locator("[data-kb-deposit-form] button[type=submit]").ClickAsync();
        await Expect(page.Locator("#kb-deposit-mode")).ToHaveValueAsync("Percent");
        await AssertAccessibleAsync(page);

        // A customer books, is sent to Stripe, comes back and waits until the webhook confirms the booking.
        var customer = await app.NewPageAsync(theme);
        await customer.RouteAsync(new Regex("^https://checkout\\.stripe\\.com/"), route =>
            route.FulfillAsync(new RouteFulfillOptions { ContentType = "text/html", Body = "<!doctype html><html lang=en><title>Stripe</title><main><h1 data-stripe-placeholder>Stripe</h1></main></html>" }));
        await customer.SetViewportSizeAsync(390, 844);
        await customer.GotoAsync($"/book/{business.Slug}");
        for (var i = 0; i < 8 && await customer.Locator("[data-kb-step=Details]").CountAsync() == 0; i++)
        {
            var times = customer.Locator("[data-kb-time]");
            if (await times.CountAsync() > 0)
            {
                await times.Last.ClickAsync();
            }
            else
            {
                await customer.Locator("[data-kb-option]").First.ClickAsync();
            }

            await customer.WaitForLoadStateAsync();
        }

        await customer.Locator("#Details_Name").FillAsync("Robin");
        await customer.Locator("#Details_Email").FillAsync($"robin-{theme}@example.test");
        await customer.Locator("main form[method=post] button[type=submit]").ClickAsync();
        await Expect(customer.Locator("[data-kb-deposit]")).ToContainTextAsync("10");
        await Expect(customer.Locator("[data-kb-payment-note]")).ToBeVisibleAsync();
        await AssertAccessibleAsync(customer);
        await customer.Locator("#Details_Agree").CheckAsync();
        await customer.Locator("[data-kb-confirm]").ClickAsync();
        await Expect(customer.Locator("[data-stripe-placeholder]")).ToBeVisibleAsync();

        var checkout = Stripe.CustomerSessions[new Uri(customer.Url).Segments[^1]];
        await customer.GotoAsync(checkout.Request.SuccessUrl.PathAndQuery);
        await Expect(customer.Locator("[data-kb-payment-state=Waiting]")).ToBeVisibleAsync();
        await AssertAccessibleAsync(customer);
        Stripe.Pay(checkout.Session.Id);
        await DeliverAsync(StripeEndpoint.Connect, FakeStripe.Event("checkout.session.completed", "checkout.session", checkout.Session.Id, account: accountId));
        await Expect(customer.Locator("[data-kb-booked]")).ToBeVisibleAsync(new() { Timeout = 15000 });

        // The owner sees the payment and can open it.
        await page.ReloadAsync();
        await Expect(page.Locator("[data-kb-payment]")).ToHaveCountAsync(1);
        await page.Locator("[data-kb-payment] a").ClickAsync();
        await Expect(page.Locator("[data-kb-refund-form]")).ToBeVisibleAsync();
        await AssertAccessibleAsync(page);
        await page.SetViewportSizeAsync(390, 844);
        await AssertNoSidewaysScrollAsync(page);
        await page.GotoAsync("/app/billing");
        await AssertNoSidewaysScrollAsync(page);
    }

    private async Task DeliverAsync(StripeEndpoint endpoint, string payload)
    {
        using var scope = app.Services.CreateScope();
        var processor = scope.ServiceProvider.GetRequiredService<StripeWebhookProcessor>();
        var secret = endpoint == StripeEndpoint.Platform ? FakeStripe.PlatformSecret : FakeStripe.ConnectSecret;
        await processor.ReceiveAsync(payload, FakeStripe.Sign(payload, secret), endpoint, Ct);
        while (await processor.ProcessPendingAsync(cancellationToken: Ct) > 0)
        {
        }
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
