using System.Globalization;
using System.Net;
using System.Text.Json;
using Booker.Application.Booking;
using Booker.Application.Configuration;
using Booker.Application.Payments;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>
/// Phase 10, customers paying the business through Stripe Connect: onboarding and the capability check, deposits and
/// full payments through Checkout on the public page, confirmation only by verified webhook, release of holds that
/// are cancelled, expire or end, automatic refunds of late payments, and refunds from the payments screen.
/// </summary>
public sealed class StripePaymentTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private StripeTestKit Kit => new(sql);

    [Fact]
    public async Task The_owner_connects_stripe_and_payments_start_only_once_stripe_reports_card_payments_active()
    {
        var kit = Kit;
        var business = await PublicBusinessSetup.CreateAsync(kit.Services, "Tailors", Ct);
        using var owner = await SignInAsync(business);

        var page = await owner.GetHtmlAsync("/app/payments");
        Assert.Contains("data-kb-connect-state=\"None\"", page, StringComparison.Ordinal);
        Assert.Contains("data-kb-deposit-form", page, StringComparison.Ordinal); // the tailoring template lets the business choose

        var started = await owner.PostFormAsync("/app/payments", "/app/payments/connect", new Dictionary<string, string>());
        Assert.Equal("connect.stripe.com", started.Headers.Location!.Host);
        var accountId = started.Headers.Location.Segments[^1];
        Assert.Equal(accountId, await kit.ScalarAsync<string>("SELECT StripeAccountId FROM dbo.KB_ConnectedStripeAccounts WHERE TenantId = @p0", business.TenantId));

        // Back from Stripe with details still missing: the account is fetched again, and it cannot take payments yet.
        var back = await owner.Http.GetAsync(new Uri("/app/payments/connect/return", UriKind.Relative), Ct);
        Assert.Equal("/app/payments", back.Headers.Location!.OriginalString);
        Assert.Contains("data-kb-connect-state=\"Pending\"", await owner.GetHtmlAsync("/app/payments"), StringComparison.Ordinal);
        Assert.False(await CanAcceptAsync(kit, business.TenantId));

        // Continuing uses the same account; an expired link makes a new one for it.
        var again = await owner.PostFormAsync("/app/payments", "/app/payments/connect", new Dictionary<string, string>());
        Assert.Equal(accountId, again.Headers.Location!.Segments[^1]);
        Assert.Equal("connect.stripe.com", (await owner.Http.GetAsync(new Uri("/app/payments/connect/refresh", UriKind.Relative), Ct)).Headers.Location!.Host);

        // Stripe turns card payments on and says so by webhook on the Connect endpoint.
        kit.Stripe.MakeReady(accountId);
        await kit.DeliverAsync(StripeEndpoint.Connect, FakeStripe.Event("account.updated", "account", accountId, account: accountId));
        Assert.Contains("data-kb-connect-state=\"Ready\"", await owner.GetHtmlAsync("/app/payments"), StringComparison.Ordinal);
        Assert.True(await CanAcceptAsync(kit, business.TenantId));

        // An account.updated for an account connected to the platform that no business here has is acknowledged and ignored.
        kit.Stripe.Accounts["acct_unknown"] = new ConnectedAccountSnapshot("acct_unknown", true, true, true, "active", "gbp", "GB");
        var stranger = await kit.DeliverAsync(StripeEndpoint.Connect, FakeStripe.Event("account.updated", "account", "acct_unknown", account: "acct_unknown"));
        Assert.Equal("Ignored", await kit.EventStatusAsync(stranger));
    }

    [Fact]
    public async Task A_deposit_is_paid_through_checkout_and_the_booking_is_confirmed_only_by_the_webhook()
    {
        var kit = Kit;
        var business = await PublicBusinessSetup.CreateAsync(kit.Services, "Tailors", Ct);
        using var owner = await SignInAsync(business);

        // The owner asks for a 20% deposit through the payments screen.
        var saved = await owner.PostFormAsync("/app/payments", "/app/payments/deposit", new Dictionary<string, string> { ["Mode"] = "Percent", ["Value"] = "20" });
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        var settings = await owner.GetHtmlAsync("/app/payments");
        Assert.Contains("<option value=\"Percent\" selected=\"selected\">", settings, StringComparison.Ordinal);
        var refused = await owner.PostFormAsync("/app/payments", "/app/payments/deposit", new Dictionary<string, string> { ["Mode"] = "Percent", ["Value"] = "150" });
        Assert.Equal("/app/payments", refused.Headers.Location!.OriginalString);

        // Without a connected account, the customer is told payment cannot be taken and nothing is booked.
        using (var early = new WebClient(sql.Web))
        {
            var (_, details) = await PublicBookingWebTests.WalkToDetailsAsync(early, business.Slug);
            var review = await PublicBookingWebTests.PostAsync(early, details, $"/book/{business.Slug}/review",
                new() { ["Details.Name"] = "Early", ["Details.Email"] = "early@example.test" });
            var html = WebUtility.HtmlDecode(await review.Content.ReadAsStringAsync(Ct));
            Assert.Contains("can't take online right now", html, StringComparison.Ordinal);
            Assert.DoesNotContain("data-kb-confirm", html, StringComparison.Ordinal);
            Assert.Equal(0, await AppointmentCountAsync(kit, business.TenantId));
        }

        var accountId = await ConnectAsync(kit, business);
        using var customer = new WebClient(sql.Web);
        var confirmed = await ConfirmAsync(customer, business.Slug, "deposit@example.test");
        Assert.Equal(HttpStatusCode.Redirect, confirmed.StatusCode);
        Assert.Equal("checkout.stripe.com", confirmed.Headers.Location!.Host);
        var sessionId = confirmed.Headers.Location.Segments[^1];
        var request = kit.Stripe.CustomerSessions[sessionId].Request;
        Assert.Equal(accountId, request.AccountId);       // a direct charge on the business's own account
        Assert.Equal(10.00m, request.Amount);             // 20% of 50.00, worked out on the server
        Assert.Equal("GBP", request.CurrencyCode);
        Assert.Equal(0m, request.ApplicationFeeAmount);    // the platform fee defaults to nothing
        Assert.Equal("Reserved", await AppointmentStatusAsync(kit, business.TenantId, request.AppointmentId));

        // Back from Stripe before the webhook: the page waits, and the booking is still only held.
        var paymentPath = request.SuccessUrl.PathAndQuery;
        Assert.StartsWith($"/book/{business.Slug}/payment/", paymentPath, StringComparison.Ordinal);
        Assert.Contains("data-kb-payment-state=\"Waiting\"", await customer.GetHtmlAsync(paymentPath), StringComparison.Ordinal);
        Assert.Equal("Waiting", await PaymentStateAsync(customer, paymentPath));

        var intent = kit.Stripe.Pay(sessionId);
        var completed = FakeStripe.Event("checkout.session.completed", "checkout.session", sessionId, account: accountId);
        await kit.DeliverAsync(StripeEndpoint.Connect, completed);
        Assert.Equal("Confirmed", await AppointmentStatusAsync(kit, business.TenantId, request.AppointmentId));
        var done = await customer.Http.GetAsync(new Uri(paymentPath, UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
        Assert.Contains("booked=true", done.Headers.Location!.OriginalString, StringComparison.Ordinal);

        // Stripe delivers the same event again, and its other completion event: one payment, recorded once.
        Assert.Equal(HttpStatusCode.OK, await kit.SendAsync(StripeEndpoint.Connect, completed));
        await kit.DeliverAsync(StripeEndpoint.Connect, FakeStripe.Event("checkout.session.async_payment_succeeded", "checkout.session", sessionId, account: accountId));
        await kit.ProcessAsync();
        Assert.Equal(1, await kit.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.KB_AppointmentPayments WHERE StripePaymentIntentId = @p0", intent));
        Assert.DoesNotContain(kit.Stripe.Refunds.Values, r => r.Refund.PaymentIntentId == intent);

        // The owner sees it, and the deposit shows on the appointment.
        var payments = await owner.GetHtmlAsync("/app/payments");
        Assert.Contains("£10.00", payments, StringComparison.Ordinal);
        Assert.Equal(10.00m, await kit.ScalarAsync<decimal>("SELECT DepositAmount FROM dbo.KB_Appointments WHERE TenantId = @p0 AND AppointmentId = @p1",
            business.TenantId, request.AppointmentId));
    }

    [Fact]
    public async Task Full_prepayment_charges_the_whole_price()
    {
        var kit = Kit;
        var business = await PublicBusinessSetup.CreateAsync(kit.Services, "Tailors", Ct);
        await SetDepositAsync(kit, business, "Full", null);
        await ConnectAsync(kit, business);

        using var customer = new WebClient(sql.Web);
        var confirmed = await ConfirmAsync(customer, business.Slug, "full@example.test");
        var request = kit.Stripe.CustomerSessions[confirmed.Headers.Location!.Segments[^1]].Request;
        Assert.Equal(50.00m, request.Amount);
        Assert.Equal("Full", await kit.ScalarAsync<string>("SELECT Kind FROM dbo.KB_PaymentCheckouts WHERE TenantId = @p0 AND PaymentCheckoutId = @p1",
            business.TenantId, request.PaymentCheckoutId));
    }

    [Fact]
    public async Task Coming_back_without_paying_or_letting_checkout_expire_releases_the_time()
    {
        var kit = Kit;
        var business = await PublicBusinessSetup.CreateAsync(kit.Services, "Tailors", Ct);
        await SetDepositAsync(kit, business, "Fixed", 15m);
        var accountId = await ConnectAsync(kit, business);

        // The customer presses back on Stripe's page.
        using var first = new WebClient(sql.Web);
        var one = kit.Stripe.CustomerSessions[(await ConfirmAsync(first, business.Slug, "back@example.test")).Headers.Location!.Segments[^1]];
        Assert.Equal(15.00m, one.Request.Amount);
        var cancelled = await first.GetHtmlAsync(one.Request.CancelUrl.PathAndQuery);
        Assert.Contains("data-kb-payment-state=\"NotPaid\"", cancelled, StringComparison.Ordinal);
        Assert.Equal("expired", kit.Stripe.CustomerSessions[one.Session.Id].Session.Status);
        Assert.Equal("Cancelled", await AppointmentStatusAsync(kit, business.TenantId, one.Request.AppointmentId));

        // Stripe's session times out.
        using var second = new WebClient(sql.Web);
        var two = kit.Stripe.CustomerSessions[(await ConfirmAsync(second, business.Slug, "slow@example.test")).Headers.Location!.Segments[^1]];
        kit.Stripe.Expire(two.Session.Id);
        await kit.DeliverAsync(StripeEndpoint.Connect, FakeStripe.Event("checkout.session.expired", "checkout.session", two.Session.Id, account: accountId));
        Assert.Equal("Cancelled", await AppointmentStatusAsync(kit, business.TenantId, two.Request.AppointmentId));
        Assert.Equal("Expired", await CheckoutStatusAsync(kit, business.TenantId, two.Request.PaymentCheckoutId));

        // The hold ends before Stripe's own 30 minutes: the worker closes the session so no one pays for a time not held.
        using var third = new WebClient(sql.Web);
        var three = kit.Stripe.CustomerSessions[(await ConfirmAsync(third, business.Slug, "late@example.test")).Headers.Location!.Segments[^1]];
        await ExpireHoldAsync(kit, business.TenantId, three.Request.AppointmentId);
        await kit.CloseStaleAsync();
        Assert.Equal("expired", kit.Stripe.CustomerSessions[three.Session.Id].Session.Status);
        Assert.Equal("Expired", await CheckoutStatusAsync(kit, business.TenantId, three.Request.PaymentCheckoutId));
        Assert.Equal("Cancelled", await AppointmentStatusAsync(kit, business.TenantId, three.Request.AppointmentId));
        Assert.Contains("data-kb-payment-state=\"NotPaid\"", await third.GetHtmlAsync(three.Request.SuccessUrl.PathAndQuery), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_payment_that_arrives_after_the_hold_has_gone_is_refunded_in_full()
    {
        var kit = Kit;
        var business = await PublicBusinessSetup.CreateAsync(kit.Services, "Tailors", Ct);
        await SetDepositAsync(kit, business, "Percent", 50m);
        var accountId = await ConnectAsync(kit, business);

        using var customer = new WebClient(sql.Web);
        var entry = kit.Stripe.CustomerSessions[(await ConfirmAsync(customer, business.Slug, "racer@example.test")).Headers.Location!.Segments[^1]];
        await ExpireHoldAsync(kit, business.TenantId, entry.Request.AppointmentId);
        using (var scope = kit.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<BookingMaintenanceService>().RunAsync(Ct); // the hold is released first
        }

        var intent = kit.Stripe.Pay(entry.Session.Id);
        await kit.DeliverAsync(StripeEndpoint.Connect, FakeStripe.Event("checkout.session.completed", "checkout.session", entry.Session.Id, account: accountId));

        var refund = Assert.Single(kit.Stripe.Refunds.Values, r => r.Refund.PaymentIntentId == intent);
        Assert.Equal(25.00m, refund.Refund.Amount);
        Assert.Equal(accountId, refund.AccountId);
        Assert.Equal("Refunded", await CheckoutStatusAsync(kit, business.TenantId, entry.Request.PaymentCheckoutId));
        Assert.Equal("Cancelled", await AppointmentStatusAsync(kit, business.TenantId, entry.Request.AppointmentId));
        Assert.Contains("data-kb-payment-state=\"Refunded\"", await customer.GetHtmlAsync(entry.Request.SuccessUrl.PathAndQuery), StringComparison.Ordinal);

        // The same event again refunds nothing more.
        await kit.DeliverAsync(StripeEndpoint.Connect, FakeStripe.Event("checkout.session.completed", "checkout.session", entry.Session.Id, account: accountId));
        Assert.Single(kit.Stripe.Refunds.Values, r => r.Refund.PaymentIntentId == intent);
    }

    [Fact]
    public async Task The_owner_refunds_part_then_the_rest_and_cannot_refund_more_than_was_paid()
    {
        var kit = Kit;
        var business = await PublicBusinessSetup.CreateAsync(kit.Services, "Tailors", Ct);
        await SetDepositAsync(kit, business, "Fixed", 20m);
        var accountId = await ConnectAsync(kit, business);
        var (paymentId, intent) = await PaidBookingAsync(kit, business, accountId, "refund@example.test");
        using var owner = await SignInAsync(business);
        var detail = $"/app/payments/{paymentId.ToString(CultureInfo.InvariantCulture)}";

        Assert.Contains("data-kb-refund-form", await owner.GetHtmlAsync(detail), StringComparison.Ordinal);
        var tooMuch = await owner.PostFormAsync(detail, detail + "/refund", new Dictionary<string, string> { ["Amount"] = "20.01" });
        Assert.Equal(detail, tooMuch.Headers.Location!.OriginalString);
        Assert.Contains("more than is left to refund", WebUtility.HtmlDecode(await owner.GetHtmlAsync(detail)), StringComparison.Ordinal);
        Assert.DoesNotContain(kit.Stripe.Refunds.Values, r => r.Refund.PaymentIntentId == intent);

        await owner.PostFormAsync(detail, detail + "/refund", new Dictionary<string, string> { ["Amount"] = "5", ["Reason"] = "Shorter fitting" });
        var partly = await owner.GetHtmlAsync(detail);
        Assert.Contains("data-kb-payment-status=\"PartiallyRefunded\"", partly, StringComparison.Ordinal);
        Assert.Contains("Shorter fitting", partly, StringComparison.Ordinal);

        await owner.PostFormAsync(detail, detail + "/refund", new Dictionary<string, string> { ["Amount"] = "15" });
        var full = await owner.GetHtmlAsync(detail);
        Assert.Contains("data-kb-payment-status=\"Refunded\"", full, StringComparison.Ordinal);
        Assert.DoesNotContain("data-kb-refund-form", full, StringComparison.Ordinal);
        Assert.Equal(20.00m, kit.Stripe.Refunds.Values.Where(r => r.Refund.PaymentIntentId == intent).Sum(r => r.Refund.Amount));

        // The webhooks for those refunds change nothing more.
        foreach (var (id, _) in kit.Stripe.Refunds.Where(r => r.Value.Refund.PaymentIntentId == intent).ToList())
        {
            await kit.DeliverAsync(StripeEndpoint.Connect, FakeStripe.Event("refund.created", "refund", id, account: accountId));
        }

        Assert.Equal(20.00m, await kit.ScalarAsync<decimal>("SELECT RefundedAmount FROM dbo.KB_AppointmentPayments WHERE StripePaymentIntentId = @p0", intent));

        // Phase 15: the business's payments reconcile after the whole flow.
        using var scope = kit.Services.CreateScope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<PaymentReconciliationService>().CheckAsync(business.TenantId, Ct));
    }

    [Fact]
    public async Task Refunds_made_in_the_stripe_dashboard_and_refused_refunds_are_reflected()
    {
        var kit = Kit;
        var business = await PublicBusinessSetup.CreateAsync(kit.Services, "Tailors", Ct);
        await SetDepositAsync(kit, business, "Fixed", 30m);
        var accountId = await ConnectAsync(kit, business);
        var (paymentId, intent) = await PaidBookingAsync(kit, business, accountId, "dashboard@example.test");

        // Pending at first, then succeeded: only the succeeded refund counts.
        var refund = kit.Stripe.DashboardRefund(accountId, intent, 12m, "pending");
        await kit.DeliverAsync(StripeEndpoint.Connect, FakeStripe.Event("refund.created", "refund", refund.Id, account: accountId));
        Assert.Equal(0m, await RefundedAsync(kit, intent));
        kit.Stripe.SetRefundStatus(refund.Id, "succeeded");
        await kit.DeliverAsync(StripeEndpoint.Connect, FakeStripe.Event("refund.updated", "refund", refund.Id, account: accountId));
        Assert.Equal(12m, await RefundedAsync(kit, intent));
        Assert.Equal("PartiallyRefunded", await kit.ScalarAsync<string>("SELECT StatusCode FROM dbo.KB_AppointmentPayments WHERE StripePaymentIntentId = @p0", intent));

        // A refund event from another account for this payment intent is not applied to this business.
        var foreign = kit.Stripe.DashboardRefund("acct_someone_else", intent, 18m);
        await kit.DeliverAsync(StripeEndpoint.Connect, FakeStripe.Event("refund.created", "refund", foreign.Id, account: "acct_someone_else"));
        Assert.Equal(12m, await RefundedAsync(kit, intent));

        // Stripe refuses: nothing is refunded and the owner is told.
        kit.Stripe.RefusedRefunds[intent] = true;
        using var owner = await SignInAsync(business);
        var detail = $"/app/payments/{paymentId.ToString(CultureInfo.InvariantCulture)}";
        await owner.PostFormAsync(detail, detail + "/refund", new Dictionary<string, string> { ["Amount"] = "5" });
        var page = WebUtility.HtmlDecode(await owner.GetHtmlAsync(detail));
        Assert.Contains("Stripe refused the refund", page, StringComparison.Ordinal);
        Assert.Contains("data-kb-refund=\"Failed\"", page, StringComparison.Ordinal);
        Assert.Equal(12m, await RefundedAsync(kit, intent));
    }

    [Fact]
    public async Task Payments_belong_to_one_business_and_need_the_financial_permission()
    {
        var kit = Kit;
        var business = await PublicBusinessSetup.CreateAsync(kit.Services, "Tailors", Ct);
        await SetDepositAsync(kit, business, "Fixed", 10m);
        var accountId = await ConnectAsync(kit, business);
        var (paymentId, _) = await PaidBookingAsync(kit, business, accountId, "mine@example.test");

        var other = await PublicBusinessSetup.CreateAsync(kit.Services, "Tailors", Ct);
        using var stranger = await SignInAsync(other);
        var path = $"/app/payments/{paymentId.ToString(CultureInfo.InvariantCulture)}";
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Http.GetAsync(new Uri(path, UriKind.Relative), Ct)).StatusCode);
        var token = await stranger.GetFormTokenAsync("/app/payments");
        using var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["Amount"] = "1", ["__RequestVerificationToken"] = token });
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Http.PostAsync(new Uri(path + "/refund", UriKind.Relative), form, Ct)).StatusCode);
        Assert.DoesNotContain("mine@example.test", await stranger.GetHtmlAsync("/app/payments"), StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ helpers

    private async Task<WebClient> SignInAsync(PublicBusinessSetup business)
    {
        var client = new WebClient(sql.Web);
        await client.LoginAsync(business.Owner!.Email, business.Owner.Password);
        return client;
    }

    private static async Task<HttpResponseMessage> ConfirmAsync(WebClient client, string slug, string email)
    {
        var (_, details) = await PublicBookingWebTests.WalkToDetailsAsync(client, slug);
        var review = await PublicBookingWebTests.PostAsync(client, details, $"/book/{slug}/review", new() { ["Details.Name"] = "Robin", ["Details.Email"] = email });
        Assert.Equal(HttpStatusCode.OK, review.StatusCode);
        var html = await review.Content.ReadAsStringAsync(Ct);
        Assert.Contains("data-kb-payment-note", html, StringComparison.Ordinal);
        return await PublicBookingWebTests.PostAsync(client, html, $"/book/{slug}/confirm", new() { ["Details.Agree"] = "true" });
    }

    /// <summary>A booking paid through Checkout and confirmed by webhook. Returns the payment id and Stripe's payment intent.</summary>
    private async Task<(long PaymentId, string Intent)> PaidBookingAsync(StripeTestKit kit, PublicBusinessSetup business, string accountId, string email)
    {
        using var customer = new WebClient(sql.Web);
        var sessionId = (await ConfirmAsync(customer, business.Slug, email)).Headers.Location!.Segments[^1];
        var intent = kit.Stripe.Pay(sessionId);
        await kit.DeliverAsync(StripeEndpoint.Connect, FakeStripe.Event("checkout.session.completed", "checkout.session", sessionId, account: accountId));
        var id = await kit.ScalarAsync<long>("SELECT AppointmentPaymentId FROM dbo.KB_AppointmentPayments WHERE StripePaymentIntentId = @p0", intent);
        Assert.True(id > 0);
        return (id, intent);
    }

    private static async Task SetDepositAsync(StripeTestKit kit, PublicBusinessSetup business, string mode, decimal? value)
    {
        using var scope = kit.Services.CreateScope();
        var configuration = scope.ServiceProvider.GetRequiredService<TenantConfigurationService>();
        await configuration.SetOverrideAsync(business.TenantId, business.OwnerUserId, "capabilities.Deposits.defaultValue",
            value?.ToString(CultureInfo.InvariantCulture), Ct);
        await configuration.SetOverrideAsync(business.TenantId, business.OwnerUserId, "capabilities.Deposits.defaultMode", $"\"{mode}\"", Ct);
    }

    private static async Task<string> ConnectAsync(StripeTestKit kit, PublicBusinessSetup business)
    {
        using var scope = kit.Services.CreateScope();
        var payments = scope.ServiceProvider.GetRequiredService<CustomerPaymentService>();
        var back = new Uri("https://www.keybooker.test/app/payments");
        var link = await payments.StartOnboardingAsync(business.TenantId, business.OwnerUserId, null, null, back, back, Ct);
        var accountId = link.Segments[^1];
        kit.Stripe.MakeReady(accountId);
        await payments.SyncAccountAsync(accountId, Ct);
        Assert.True(await payments.CanAcceptPaymentsAsync(business.TenantId, Ct));
        return accountId;
    }

    private static async Task<bool> CanAcceptAsync(StripeTestKit kit, int tenantId)
    {
        using var scope = kit.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<CustomerPaymentService>().CanAcceptPaymentsAsync(tenantId, Ct);
    }

    private static Task ExpireHoldAsync(StripeTestKit kit, int tenantId, long appointmentId) =>
        kit.ExecuteAsync("""
            DECLARE @Past DATETIME2 (0) = DATEADD(MINUTE, -1, SYSUTCDATETIME());
            UPDATE dbo.KB_Appointments SET HoldExpiresUtc = @Past WHERE TenantId = @p0 AND AppointmentId = @p1 AND StatusCode = 'Reserved';
            UPDATE dbo.KB_AppointmentStaff SET HoldExpiresUtc = @Past WHERE TenantId = @p0 AND AppointmentId = @p1 AND HoldExpiresUtc IS NOT NULL;
            UPDATE dbo.KB_AppointmentResources SET HoldExpiresUtc = @Past WHERE TenantId = @p0 AND AppointmentId = @p1 AND HoldExpiresUtc IS NOT NULL;
            """, tenantId, appointmentId);

    private static Task<string?> AppointmentStatusAsync(StripeTestKit kit, int tenantId, long appointmentId) =>
        kit.ScalarAsync<string>("SELECT StatusCode FROM dbo.KB_Appointments WHERE TenantId = @p0 AND AppointmentId = @p1", tenantId, appointmentId);

    private static Task<string?> CheckoutStatusAsync(StripeTestKit kit, int tenantId, long checkoutId) =>
        kit.ScalarAsync<string>("SELECT StatusCode FROM dbo.KB_PaymentCheckouts WHERE TenantId = @p0 AND PaymentCheckoutId = @p1", tenantId, checkoutId);

    private static Task<int> AppointmentCountAsync(StripeTestKit kit, int tenantId) =>
        kit.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.KB_Appointments WHERE TenantId = @p0", tenantId);

    private static async Task<decimal> RefundedAsync(StripeTestKit kit, string intent) =>
        await kit.ScalarAsync<decimal>("SELECT RefundedAmount FROM dbo.KB_AppointmentPayments WHERE StripePaymentIntentId = @p0", intent);

    private static async Task<string> PaymentStateAsync(WebClient client, string paymentPath)
    {
        var json = await client.Http.GetStringAsync(new Uri(paymentPath + "/status", UriKind.Relative), Ct);
        return JsonDocument.Parse(json).RootElement.GetProperty("state").GetString()!;
    }
}
