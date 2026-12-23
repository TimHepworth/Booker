using System.Net;
using System.Text.Json;
using Booker.Application.Payments;
using Booker.Application.Sms;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>
/// Phase 11, buying SMS credits (spec §25): the packages and their discounts, Stripe Checkout with each package's own
/// price, credits added only from a verified webhook and only once, amount checks, expiry and refunds.
/// </summary>
public sealed class SmsCreditPurchaseTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private StripeTestKit Kit => new(sql);

    private async Task<SmsBalance> BalanceAsync(int tenantId)
    {
        await using var scope = sql.Web.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<SmsWalletService>().GetBalanceAsync(tenantId, Ct);
    }

    private static async Task<string> BuyAsync(WebClient client, string package)
    {
        var started = await client.PostFormAsync("/app/sms", "/app/sms/buy", new Dictionary<string, string> { ["package"] = package });
        Assert.Equal(HttpStatusCode.Redirect, started.StatusCode);
        var location = started.Headers.Location!;
        Assert.Equal("checkout.stripe.com", location.Host);
        return location.Segments[^1];
    }

    private static async Task<string> StatusAsync(WebClient client, long purchaseId)
    {
        using var response = await client.Http.GetAsync(new Uri($"/app/sms/purchases/{purchaseId}/status", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct)).RootElement.GetProperty("state").GetString()!;
    }

    [Fact]
    public async Task Credits_are_added_only_when_stripe_confirms_payment_and_only_once()
    {
        var kit = Kit;
        var owner = await TestData.CreateOwnerAsync(kit.Services, "Sms Buyer", planCode: null);
        using var client = new WebClient(sql.Web);
        await client.LoginAsync(owner.Email, owner.Password);

        // The page shows every package on sale with its price per credit and saving; the recommended one stands out.
        var page = await client.GetHtmlAsync("/app/sms");
        Assert.Contains("data-kb-sms-available=\"0\"", page, StringComparison.Ordinal);
        Assert.Contains("data-kb-nav=\"sms\"", page, StringComparison.Ordinal);
        foreach (var package in BookerWebFactory.SmsPackages)
        {
            Assert.Contains($"data-kb-sms-buy=\"{package}\"", page, StringComparison.Ordinal);
        }

        Assert.Contains("data-kb-sms-package=\"Sms2500\"", page, StringComparison.Ordinal);
        Assert.DoesNotContain("data-kb-sms-buy=\"Sms2500\"", page, StringComparison.Ordinal); // no Stripe price linked: not sold
        Assert.Contains("data-kb-sms-recommended", page, StringComparison.Ordinal);
        Assert.Contains("data-kb-sms-saving=\"16\"", page, StringComparison.Ordinal); // 250 for £12.50 is 16.7% less per credit than 50 for £3
        Assert.Contains("data-kb-sms-purchases-empty", page, StringComparison.Ordinal);

        var sessionId = await BuyAsync(client, "Sms250");
        var request = kit.Stripe.CreditCheckouts[sessionId];
        Assert.Equal(BookerWebFactory.SmsPriceId("Sms250"), request.PriceId);
        Assert.Equal(owner.TenantId, request.TenantId);
        Assert.Equal(owner.TenantId, kit.Stripe.Customers[request.CustomerId].TenantId);
        Assert.EndsWith($"/app/sms?checkout=success&purchase={request.PurchaseId}", request.SuccessUrl.ToString(), StringComparison.Ordinal);

        // Back from Stripe before the webhook: no credits, the page waits.
        var waiting = await client.GetHtmlAsync($"/app/sms?checkout=success&purchase={request.PurchaseId}");
        Assert.Contains("data-kb-sms-waiting", waiting, StringComparison.Ordinal);
        Assert.Contains($"data-kb-poll=\"/app/sms/purchases/{request.PurchaseId}/status\"", waiting, StringComparison.Ordinal);
        Assert.Equal("Waiting", await StatusAsync(client, request.PurchaseId));
        Assert.Equal(0, (await BalanceAsync(owner.TenantId)).AvailableCredits);

        // A forged event for a session Stripe has not completed adds nothing.
        await kit.DeliverAsync(StripeEndpoint.Platform, FakeStripe.Event("checkout.session.completed", "checkout.session", sessionId));
        Assert.Equal(0, (await BalanceAsync(owner.TenantId)).AvailableCredits);

        kit.Stripe.PayCredits(sessionId, 12.50m);
        var completed = FakeStripe.Event("checkout.session.completed", "checkout.session", sessionId);
        Assert.Equal("Processed", await kit.EventStatusAsync(await kit.DeliverAsync(StripeEndpoint.Platform, completed)));
        Assert.Equal(new SmsBalance(250, 0, 250, 0), await BalanceAsync(owner.TenantId));
        Assert.Equal("Paid", await StatusAsync(client, request.PurchaseId));

        // Stripe retries, and other events about the same session: still 250.
        Assert.Equal(HttpStatusCode.OK, await kit.SendAsync(StripeEndpoint.Platform, completed));
        await kit.DeliverAsync(StripeEndpoint.Platform, FakeStripe.Event("checkout.session.completed", "checkout.session", sessionId));
        await kit.DeliverAsync(StripeEndpoint.Platform, FakeStripe.Event("checkout.session.async_payment_succeeded", "checkout.session", sessionId));
        Assert.Equal(new SmsBalance(250, 0, 250, 0), await BalanceAsync(owner.TenantId));
        Assert.Equal(1, await kit.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.KB_SmsCreditTransactions WHERE TenantId = @p0 AND Kind = 'Purchase'", owner.TenantId));

        var done = await client.GetHtmlAsync($"/app/sms?checkout=success&purchase={request.PurchaseId}");
        Assert.Contains("data-kb-sms-done", done, StringComparison.Ordinal);
        Assert.Contains("data-kb-sms-available=\"250\"", done, StringComparison.Ordinal);
        Assert.Contains($"data-kb-sms-purchase=\"{request.PurchaseId}\" data-kb-sms-purchase-status=\"Paid\"", done, StringComparison.Ordinal);
        Assert.Contains("data-kb-sms-entry=\"Purchase\"", done, StringComparison.Ordinal);

        // Phase 15: the purchase reconciles with the ledger (credited exactly once).
        using var scope = kit.Services.CreateScope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<Booker.Application.Payments.PaymentReconciliationService>().CheckAsync(owner.TenantId, Ct));
    }

    [Fact]
    public async Task The_same_paid_session_applied_many_times_at_once_adds_credits_once()
    {
        var kit = Kit;
        var owner = await TestData.CreateOwnerAsync(kit.Services, "Sms Parallel Webhooks", planCode: null);
        using var client = new WebClient(sql.Web);
        await client.LoginAsync(owner.Email, owner.Password);
        var sessionId = await BuyAsync(client, "Sms100");
        kit.Stripe.PayCredits(sessionId, 5.50m);
        var session = await kit.Stripe.GetCheckoutSessionAsync(sessionId, Ct);

        await Task.WhenAll(Enumerable.Range(0, 20).Select(async _ =>
        {
            await using var scope = sql.Web.Services.CreateAsyncScope();
            Assert.True(await scope.ServiceProvider.GetRequiredService<SmsCreditService>().ApplyCheckoutAsync(session, Ct));
        }));

        Assert.Equal(new SmsBalance(100, 0, 100, 0), await BalanceAsync(owner.TenantId));
        Assert.Empty(await ReconcileAsync(owner.TenantId));
    }

    [Fact]
    public async Task A_payment_that_does_not_match_the_package_adds_nothing()
    {
        var kit = Kit;
        var owner = await TestData.CreateOwnerAsync(kit.Services, "Sms Mismatch", planCode: null);
        using var client = new WebClient(sql.Web);
        await client.LoginAsync(owner.Email, owner.Password);

        var cheap = await BuyAsync(client, "Sms1000");
        kit.Stripe.PayCredits(cheap, 3.00m);
        Assert.Equal("Failed", await kit.EventStatusAsync(
            await kit.DeliverAsync(StripeEndpoint.Platform, FakeStripe.Event("checkout.session.completed", "checkout.session", cheap))));

        var wrongCurrency = await BuyAsync(client, "Sms50");
        kit.Stripe.PayCredits(wrongCurrency, 3.00m, "EUR");
        Assert.Equal("Failed", await kit.EventStatusAsync(
            await kit.DeliverAsync(StripeEndpoint.Platform, FakeStripe.Event("checkout.session.completed", "checkout.session", wrongCurrency))));

        Assert.Equal(new SmsBalance(0, 0, 0, 0), await BalanceAsync(owner.TenantId));
    }

    [Fact]
    public async Task An_expired_checkout_adds_nothing_and_a_late_payment_still_counts_once()
    {
        var kit = Kit;
        var owner = await TestData.CreateOwnerAsync(kit.Services, "Sms Expired", planCode: null);
        using var client = new WebClient(sql.Web);
        await client.LoginAsync(owner.Email, owner.Password);

        var abandoned = await BuyAsync(client, "Sms50");
        var purchaseId = kit.Stripe.CreditCheckouts[abandoned].PurchaseId;
        kit.Stripe.ExpireCredits(abandoned);
        await kit.DeliverAsync(StripeEndpoint.Platform, FakeStripe.Event("checkout.session.expired", "checkout.session", abandoned));
        Assert.Equal("Expired", await StatusAsync(client, purchaseId));
        Assert.Equal(0, (await BalanceAsync(owner.TenantId)).AvailableCredits);
        Assert.Contains("data-kb-sms-cancelled", await client.GetHtmlAsync($"/app/sms?checkout=success&purchase={purchaseId}"), StringComparison.Ordinal);

        // A delayed payment method confirmed after all: Stripe's word wins and the credits arrive, once.
        var slow = await BuyAsync(client, "Sms100");
        var slowId = kit.Stripe.CreditCheckouts[slow].PurchaseId;
        kit.Stripe.PayCredits(slow, 5.50m, paymentStatus: "unpaid");
        await kit.DeliverAsync(StripeEndpoint.Platform, FakeStripe.Event("checkout.session.completed", "checkout.session", slow));
        Assert.Equal("Waiting", await StatusAsync(client, slowId));
        kit.Stripe.PayCredits(slow, 5.50m);
        await kit.DeliverAsync(StripeEndpoint.Platform, FakeStripe.Event("checkout.session.async_payment_succeeded", "checkout.session", slow));
        Assert.Equal(100, (await BalanceAsync(owner.TenantId)).AvailableCredits);

        // An asynchronous payment that fails closes its purchase without credits.
        var failing = await BuyAsync(client, "Sms50");
        var failingId = kit.Stripe.CreditCheckouts[failing].PurchaseId;
        kit.Stripe.PayCredits(failing, 3.00m, paymentStatus: "unpaid");
        await kit.DeliverAsync(StripeEndpoint.Platform, FakeStripe.Event("checkout.session.async_payment_failed", "checkout.session", failing));
        Assert.Equal("Expired", await StatusAsync(client, failingId));
        Assert.Equal(100, (await BalanceAsync(owner.TenantId)).AvailableCredits);
    }

    [Fact]
    public async Task Refunds_remove_credits_as_far_as_the_balance_allows_and_record_the_shortfall()
    {
        var kit = Kit;
        var owner = await TestData.CreateOwnerAsync(kit.Services, "Sms Refund", planCode: null);
        using var client = new WebClient(sql.Web);
        await client.LoginAsync(owner.Email, owner.Password);
        var sessionId = await BuyAsync(client, "Sms100");
        var purchaseId = kit.Stripe.CreditCheckouts[sessionId].PurchaseId;
        var intent = kit.Stripe.PayCredits(sessionId, 5.50m);
        await kit.DeliverAsync(StripeEndpoint.Platform, FakeStripe.Event("checkout.session.completed", "checkout.session", sessionId));
        Assert.Equal(100, (await BalanceAsync(owner.TenantId)).AvailableCredits);

        // Half refunded: half the credits go.
        var charge = kit.Stripe.RefundCharge(intent, 2.75m);
        await kit.DeliverAsync(StripeEndpoint.Platform, FakeStripe.Event("charge.refunded", "charge", charge));
        Assert.Equal(50, (await BalanceAsync(owner.TenantId)).AvailableCredits);
        Assert.Equal("PartiallyRefunded", await StatusAsync(client, purchaseId));

        // 40 are used, then the rest is refunded: only 10 are left to remove; 40 are recorded as a shortfall.
        await using (var scope = sql.Web.Services.CreateAsyncScope())
        {
            var wallet = scope.ServiceProvider.GetRequiredService<SmsWalletService>();
            await wallet.ReserveAsync(owner.TenantId, "refund-msg", 40, Ct);
            await wallet.ConsumeAsync(owner.TenantId, "refund-msg", Ct);
        }

        kit.Stripe.RefundCharge(intent, 5.50m);
        var refunded = FakeStripe.Event("charge.refunded", "charge", charge);
        await kit.DeliverAsync(StripeEndpoint.Platform, refunded);
        await kit.DeliverAsync(StripeEndpoint.Platform, FakeStripe.Event("charge.refunded", "charge", charge)); // a later event for the same total
        Assert.Equal(new SmsBalance(0, 0, 100, 40), await BalanceAsync(owner.TenantId));
        Assert.Equal("Refunded", await StatusAsync(client, purchaseId));
        Assert.Equal(40, await kit.ScalarAsync<int>("SELECT RefundShortfall FROM dbo.KB_SmsCreditPurchases WHERE TenantId = @p0 AND SmsCreditPurchaseId = @p1", owner.TenantId, purchaseId));
        Assert.Equal(60, await kit.ScalarAsync<int>("SELECT CreditsRemoved FROM dbo.KB_SmsCreditPurchases WHERE TenantId = @p0 AND SmsCreditPurchaseId = @p1", owner.TenantId, purchaseId));
        Assert.Equal(-60, await kit.ScalarAsync<int>(
            "SELECT SUM(AvailableDelta) FROM dbo.KB_SmsCreditTransactions WHERE TenantId = @p0 AND Kind = 'RefundAdjustment'", owner.TenantId));
        Assert.Empty(await ReconcileAsync(owner.TenantId));
    }

    [Fact]
    public async Task A_refund_on_a_charge_that_is_not_an_sms_purchase_is_ignored()
    {
        var kit = Kit;
        var charge = new StripeChargeSnapshot(FakeStripe.NewId("ch"), FakeStripe.NewId("pi"), 10m, 10m, "GBP");
        kit.Stripe.Charges[charge.Id] = charge;
        Assert.Equal("Ignored", await kit.EventStatusAsync(await kit.DeliverAsync(StripeEndpoint.Platform, FakeStripe.Event("charge.refunded", "charge", charge.Id))));
    }

    [Fact]
    public async Task Only_people_allowed_to_buy_credits_see_them_and_unavailable_packages_cannot_be_bought()
    {
        var kit = Kit;
        var owner = await TestData.CreateOwnerAsync(kit.Services, "Sms Rules", planCode: null);
        using var client = new WebClient(sql.Web);
        await client.LoginAsync(owner.Email, owner.Password);

        var refused = await client.PostFormAsync("/app/sms", "/app/sms/buy", new Dictionary<string, string> { ["package"] = "Sms2500" });
        Assert.Equal(HttpStatusCode.Redirect, refused.StatusCode);
        Assert.Equal("/app/sms", refused.Headers.Location!.ToString());
        Assert.Equal(0, await kit.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.KB_SmsCreditPurchases WHERE TenantId = @p0", owner.TenantId));
        Assert.DoesNotContain(kit.Stripe.CreditCheckouts.Values, r => r.TenantId == owner.TenantId);

        // Another business's purchase is not visible.
        var other = await TestData.CreateOwnerAsync(kit.Services, "Sms Rules Other", planCode: null);
        using var otherClient = new WebClient(sql.Web);
        await otherClient.LoginAsync(other.Email, other.Password);
        var sessionId = await BuyAsync(otherClient, "Sms50");
        var otherPurchase = kit.Stripe.CreditCheckouts[sessionId].PurchaseId;
        using var probe = await client.Http.GetAsync(new Uri($"/app/sms/purchases/{otherPurchase}/status", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.NotFound, probe.StatusCode);
    }

    private async Task<IReadOnlyList<SmsWalletMismatch>> ReconcileAsync(int tenantId)
    {
        await using var scope = sql.Web.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<SmsWalletService>().ReconcileAsync(tenantId, Ct);
    }
}
