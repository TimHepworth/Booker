using System.Net;
using System.Text.Json;
using Booker.Application.Entitlements;
using Booker.Application.Payments;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>
/// Phase 10, the KeyBooker subscription through Stripe: webhook signatures, the inbox's idempotency, Checkout
/// and the Customer Portal over HTTP, grace periods, out-of-order events, downgrades and invoices.
/// </summary>
public sealed class StripeBillingTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private StripeTestKit Kit => new(sql);

    [Fact]
    public async Task Only_genuine_recent_events_for_the_right_endpoint_are_accepted()
    {
        var kit = Kit;
        var payload = FakeStripe.Event("invoice.paid", "invoice", "in_unknown");
        var id = JsonDocument.Parse(payload).RootElement.GetProperty("id").GetString()!;

        // Signed for one body, sent with another.
        var tampered = payload.Replace("in_unknown", "in_tampered", StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.BadRequest, await kit.SendRawAsync(StripeEndpoint.Platform, tampered, FakeStripe.Sign(payload, FakeStripe.PlatformSecret)));
        Assert.Equal(HttpStatusCode.BadRequest, await kit.SendRawAsync(StripeEndpoint.Platform, payload, null));
        Assert.Equal(HttpStatusCode.BadRequest, await kit.SendAsync(StripeEndpoint.Platform, payload, FakeStripe.ConnectSecret));
        Assert.Equal(HttpStatusCode.BadRequest, await kit.SendAsync(StripeEndpoint.Platform, payload, "whsec_someone_else"));
        Assert.Equal(HttpStatusCode.BadRequest, await kit.SendAsync(StripeEndpoint.Platform, payload, signedAt: DateTimeOffset.UtcNow.AddMinutes(-10)));
        Assert.Equal(HttpStatusCode.BadRequest, await kit.SendAsync(StripeEndpoint.Connect, payload)); // a Connect event must name its account
        Assert.Null(await kit.EventStatusAsync(id));

        Assert.Equal(HttpStatusCode.OK, await kit.SendAsync(StripeEndpoint.Platform, payload));
        Assert.Equal(HttpStatusCode.OK, await kit.SendAsync(StripeEndpoint.Platform, payload)); // Stripe retries: acknowledged, stored once
        Assert.Equal(1, await kit.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.KB_StripeWebhookEvents WHERE StripeEventId = @p0", id));
    }

    [Fact]
    public async Task Checkout_changes_the_plan_only_when_stripe_confirms_and_repeated_events_change_nothing()
    {
        var kit = Kit;
        var owner = await TestData.CreateOwnerAsync(kit.Services, "Billing Checkout", planCode: null);
        using var client = new WebClient(sql.Web);
        await client.LoginAsync(owner.Email, owner.Password);

        var page = await client.GetHtmlAsync("/app/billing");
        Assert.Contains("data-kb-plan=\"Free\"", page, StringComparison.Ordinal);
        Assert.Contains("data-kb-billing-buy=\"Standard-Month\"", page, StringComparison.Ordinal);
        Assert.Contains("data-kb-invoices-empty", page, StringComparison.Ordinal);

        var started = await client.PostFormAsync("/app/billing", "/app/billing/checkout", new Dictionary<string, string> { ["plan"] = "Standard", ["interval"] = "Month" });
        Assert.Equal(HttpStatusCode.Redirect, started.StatusCode);
        var location = started.Headers.Location!;
        Assert.Equal("checkout.stripe.com", location.Host);
        var sessionId = location.Segments[^1];
        var request = kit.Stripe.SubscriptionCheckouts[sessionId];
        Assert.Equal(BookerWebFactory.PriceId("Standard", "Month"), request.PriceId);
        Assert.Equal(owner.TenantId, kit.Stripe.Customers[request.CustomerId].TenantId);
        Assert.EndsWith("/app/billing?checkout=success", request.SuccessUrl.ToString(), StringComparison.Ordinal);

        // Back from Stripe before the webhook: nothing has changed, and the page waits.
        var waiting = await client.GetHtmlAsync("/app/billing?checkout=success");
        Assert.Contains("data-kb-billing-waiting", waiting, StringComparison.Ordinal);
        Assert.Contains("data-kb-plan=\"Free\"", waiting, StringComparison.Ordinal);
        Assert.Equal("Waiting", await StatusAsync(client));

        // A forged success is not a payment: the subscription only exists once Stripe has it.
        var subscription = kit.Stripe.CompleteSubscriptionCheckout(sessionId);
        var completed = FakeStripe.Event("checkout.session.completed", "checkout.session", sessionId);
        await kit.DeliverAsync(StripeEndpoint.Platform, completed);
        Assert.Equal("Processed", await kit.EventStatusAsync(JsonDocument.Parse(completed).RootElement.GetProperty("id").GetString()!));
        Assert.Equal("Active", await StatusAsync(client));
        var done = await client.GetHtmlAsync("/app/billing?checkout=success");
        Assert.Contains("data-kb-billing-done", done, StringComparison.Ordinal);
        Assert.Contains("data-kb-plan=\"Standard\"", done, StringComparison.Ordinal);

        // The same event again, and Stripe's own subscription events for the same change: one subscription, one change.
        Assert.Equal(HttpStatusCode.OK, await kit.SendAsync(StripeEndpoint.Platform, completed));
        await kit.DeliverAsync(StripeEndpoint.Platform, FakeStripe.Event("customer.subscription.created", "subscription", subscription.Id));
        await kit.DeliverAsync(StripeEndpoint.Platform, FakeStripe.Event("customer.subscription.updated", "subscription", subscription.Id));
        await kit.ProcessAsync();
        Assert.Equal(1, await kit.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.KB_TenantSubscriptions WHERE StripeSubscriptionId = @p0", subscription.Id));
        Assert.Equal(1, await kit.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.KB_SubscriptionEvents WHERE TenantId = @p0 AND EventType = 'StripeSync'", owner.TenantId));
        Assert.Equal(request.CustomerId, await kit.ScalarAsync<string>("SELECT StripeCustomerId FROM dbo.KB_StripeCustomers WHERE TenantId = @p0", owner.TenantId));

        // With a live subscription, buying again goes to the Customer Portal instead of a second Checkout.
        var again = await client.PostFormAsync("/app/billing", "/app/billing/checkout", new Dictionary<string, string> { ["plan"] = "Professional", ["interval"] = "Year" });
        Assert.Equal("billing.stripe.com", again.Headers.Location!.Host);
        var portal = await client.PostFormAsync("/app/billing", "/app/billing/portal", new Dictionary<string, string>());
        Assert.Equal("billing.stripe.com", portal.Headers.Location!.Host);
        Assert.Contains(request.CustomerId, kit.Stripe.PortalCustomers);

        // Invoices arrive by webhook and are listed with Stripe's links; drafts are not shown.
        var paid = kit.Stripe.SetInvoice(request.CustomerId, "paid", 5.99m);
        var draft = kit.Stripe.SetInvoice(request.CustomerId, "draft", 5.99m);
        await kit.DeliverAsync(StripeEndpoint.Platform, FakeStripe.Event("invoice.paid", "invoice", paid.Id));
        await kit.DeliverAsync(StripeEndpoint.Platform, FakeStripe.Event("invoice.created", "invoice", draft.Id));
        var invoices = await client.GetHtmlAsync("/app/billing");
        Assert.Contains($"data-kb-invoice=\"{paid.Id}\"", invoices, StringComparison.Ordinal);
        Assert.DoesNotContain(draft.Id, invoices, StringComparison.Ordinal);
        Assert.Contains("£5.99", invoices, StringComparison.Ordinal);
        Assert.Contains(paid.HostedInvoiceUrl!, invoices, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_failed_payment_starts_a_grace_period_and_events_out_of_order_settle_on_stripes_latest_state()
    {
        var kit = Kit;
        var (owner, customerId, subscriptionId) = await SubscribedAsync(kit, "Billing Grace", "Professional");

        // past_due: full access during the grace period.
        kit.Stripe.SetSubscription(subscriptionId, customerId, BookerWebFactory.PriceId("Professional", "Month"), "past_due");
        await kit.DeliverAsync(StripeEndpoint.Platform, FakeStripe.Event("customer.subscription.updated", "subscription", subscriptionId));
        var set = await EntitlementsAsync(kit, owner.TenantId);
        Assert.Equal("Professional", set.PlanCode);
        Assert.Equal(SubscriptionStatus.GracePeriod, set.StatusCode);
        Assert.NotNull(set.GraceEndsUtc);
        Assert.InRange(set.GraceEndsUtc!.Value, DateTime.UtcNow.AddDays(13), DateTime.UtcNow.AddDays(15));

        // The card is fixed. Then an older "past_due" event arrives late: Stripe's current state (active) wins.
        kit.Stripe.SetSubscription(subscriptionId, customerId, BookerWebFactory.PriceId("Professional", "Month"), "active");
        await kit.DeliverAsync(StripeEndpoint.Platform, FakeStripe.Event("customer.subscription.updated", "subscription", subscriptionId));
        await kit.DeliverAsync(StripeEndpoint.Platform,
            FakeStripe.Event("customer.subscription.updated", "subscription", subscriptionId, created: DateTimeOffset.UtcNow.AddMinutes(-3)));
        set = await EntitlementsAsync(kit, owner.TenantId);
        Assert.Equal(SubscriptionStatus.Active, set.StatusCode);
        Assert.Null(set.GraceEndsUtc);

        // A new subscription replaces the old one; the old one's deletion, arriving afterwards, does not end the new one.
        var replacement = kit.Stripe.SetSubscription(FakeStripe.NewId("sub"), customerId, BookerWebFactory.PriceId("Standard", "Year"), "active");
        await kit.DeliverAsync(StripeEndpoint.Platform, FakeStripe.Event("customer.subscription.created", "subscription", replacement.Id));
        kit.Stripe.SetSubscription(subscriptionId, customerId, BookerWebFactory.PriceId("Professional", "Month"), "canceled");
        await kit.DeliverAsync(StripeEndpoint.Platform, FakeStripe.Event("customer.subscription.deleted", "subscription", subscriptionId));
        set = await EntitlementsAsync(kit, owner.TenantId);
        Assert.Equal("Standard", set.PlanCode);
        Assert.Equal(SubscriptionStatus.Active, set.StatusCode);

        // Cancelling the live one falls back to the free plan. Nothing is deleted.
        kit.Stripe.SetSubscription(replacement.Id, customerId, BookerWebFactory.PriceId("Standard", "Year"), "canceled");
        await kit.DeliverAsync(StripeEndpoint.Platform, FakeStripe.Event("customer.subscription.deleted", "subscription", replacement.Id));
        set = await EntitlementsAsync(kit, owner.TenantId);
        Assert.Equal("Free", set.PlanCode);
        Assert.True(set.IsFallback);
        Assert.Equal(2, await kit.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.KB_TenantSubscriptions WHERE TenantId = @p0 AND StripeSubscriptionId IS NOT NULL", owner.TenantId));
    }

    [Fact]
    public async Task A_downgrade_in_the_portal_applies_the_lower_limits_without_deleting_anything()
    {
        var kit = Kit;
        var (owner, customerId, subscriptionId) = await SubscribedAsync(kit, "Billing Downgrade", "Professional");
        using (var scope = kit.Services.CreateScope())
        {
            var staff = scope.ServiceProvider.GetRequiredService<Booker.Application.Management.IStaffRepository>();
            var actor = new Booker.Application.Management.Actor(owner.TenantId, owner.UserId);
            for (var i = 0; i < 6; i++)
            {
                await staff.CreateAsync(actor, new Booker.Application.Management.StaffInput("Member " + i, null, null, "blue", true, i, null), Ct);
            }
        }

        kit.Stripe.SetSubscription(subscriptionId, customerId, BookerWebFactory.PriceId("Standard", "Month"), "active");
        await kit.DeliverAsync(StripeEndpoint.Platform, FakeStripe.Event("customer.subscription.updated", "subscription", subscriptionId));

        var set = await EntitlementsAsync(kit, owner.TenantId);
        Assert.Equal("Standard", set.PlanCode);
        Assert.Equal(6, await kit.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.KB_Staff WHERE TenantId = @p0", owner.TenantId));
        Assert.Equal(5, await kit.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.KB_Staff WHERE TenantId = @p0 AND IsBookable = 1", owner.TenantId));

        // The card keeps failing: the grace period runs out (the business is already on Free), then Stripe cancels.
        kit.Stripe.SetSubscription(subscriptionId, customerId, BookerWebFactory.PriceId("Standard", "Month"), "past_due");
        await kit.DeliverAsync(StripeEndpoint.Platform, FakeStripe.Event("customer.subscription.updated", "subscription", subscriptionId));
        await kit.ExecuteAsync("UPDATE dbo.KB_TenantSubscriptions SET GraceEndsUtc = DATEADD(MINUTE, -1, SYSUTCDATETIME()) WHERE StripeSubscriptionId = @p0", subscriptionId);
        kit.Stripe.SetSubscription(subscriptionId, customerId, BookerWebFactory.PriceId("Standard", "Month"), "canceled");
        await kit.DeliverAsync(StripeEndpoint.Platform, FakeStripe.Event("customer.subscription.deleted", "subscription", subscriptionId));
        Assert.Equal("Free", (await EntitlementsAsync(kit, owner.TenantId)).PlanCode);
        Assert.Equal(6, await kit.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.KB_Staff WHERE TenantId = @p0", owner.TenantId));
        Assert.Equal(1, await kit.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.KB_Staff WHERE TenantId = @p0 AND IsBookable = 1", owner.TenantId));
    }

    [Fact]
    public async Task An_event_that_fails_is_retried_later_and_does_not_block_the_others()
    {
        var kit = Kit;
        var unknown = FakeStripe.Event("customer.subscription.updated", "subscription", "sub_does_not_exist");
        var ignored = FakeStripe.Event("product.created", "product", "prod_x");
        var unknownId = await kit.DeliverAsync(StripeEndpoint.Platform, unknown);
        var ignoredId = await kit.DeliverAsync(StripeEndpoint.Platform, ignored);

        Assert.Equal("Failed", await kit.EventStatusAsync(unknownId));
        Assert.Equal(1, await kit.ScalarAsync<int>("SELECT Attempts FROM dbo.KB_StripeWebhookEvents WHERE StripeEventId = @p0", unknownId));
        Assert.True(await kit.ScalarAsync<DateTime>("SELECT NextAttemptUtc FROM dbo.KB_StripeWebhookEvents WHERE StripeEventId = @p0", unknownId) > DateTime.UtcNow);
        Assert.Equal("Ignored", await kit.EventStatusAsync(ignoredId));

        // After the last attempt it is set aside for an administrator rather than retried for ever.
        await kit.ExecuteAsync("UPDATE dbo.KB_StripeWebhookEvents SET Attempts = 7, NextAttemptUtc = DATEADD(SECOND, -1, SYSUTCDATETIME()) WHERE StripeEventId = @p0", unknownId);
        await kit.ProcessAsync();
        Assert.Equal("Dead", await kit.EventStatusAsync(unknownId));
    }

    [Fact]
    public async Task Billing_needs_the_subscription_permission_and_refuses_unknown_plans()
    {
        var kit = Kit;
        var owner = await TestData.CreateOwnerAsync(kit.Services, "Billing Refusals", planCode: null);
        using var client = new WebClient(sql.Web);
        await client.LoginAsync(owner.Email, owner.Password);

        var refused = await client.PostFormAsync("/app/billing", "/app/billing/checkout", new Dictionary<string, string> { ["plan"] = "Free", ["interval"] = "Month" });
        Assert.Equal(HttpStatusCode.Redirect, refused.StatusCode);
        Assert.Equal("/app/billing", refused.Headers.Location!.OriginalString);
        Assert.Contains("cannot be bought online", WebUtility.HtmlDecode(await client.GetHtmlAsync("/app/billing")), StringComparison.Ordinal);

        var bad = await client.PostFormAsync("/app/billing", "/app/billing/checkout", new Dictionary<string, string> { ["plan"] = "Standard", ["interval"] = "Week" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        var portal = await client.PostFormAsync("/app/billing", "/app/billing/portal", new Dictionary<string, string>());
        Assert.Equal("/app/billing", portal.Headers.Location!.OriginalString);

        using var anonymous = new WebClient(sql.Web);
        var redirect = await anonymous.Http.GetAsync(new Uri("/app/billing", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.Redirect, redirect.StatusCode);
        Assert.Contains("/login", redirect.Headers.Location!.OriginalString, StringComparison.Ordinal);
    }

    /// <summary>A business that has bought <paramref name="plan"/> through Checkout, confirmed by webhook.</summary>
    private static async Task<(TestOwner Owner, string CustomerId, string SubscriptionId)> SubscribedAsync(StripeTestKit kit, string name, string plan)
    {
        var owner = await TestData.CreateOwnerAsync(kit.Services, name, planCode: null);
        string sessionUrl;
        using (var scope = kit.Services.CreateScope())
        {
            var billing = scope.ServiceProvider.GetRequiredService<BillingService>();
            var back = new Uri("https://www.keybooker.test/app/billing");
            sessionUrl = (await billing.StartAsync(owner.TenantId, name, owner.Email, plan, "Month", "GBP", back, back, back, Ct)).ToString();
        }

        var sessionId = new Uri(sessionUrl).Segments[^1];
        var subscription = kit.Stripe.CompleteSubscriptionCheckout(sessionId);
        await kit.DeliverAsync(StripeEndpoint.Platform, FakeStripe.Event("checkout.session.completed", "checkout.session", sessionId));
        Assert.Equal(plan, (await EntitlementsAsync(kit, owner.TenantId)).PlanCode);
        return (owner, subscription.CustomerId, subscription.Id);
    }

    private static async Task<EntitlementSet> EntitlementsAsync(StripeTestKit kit, int tenantId)
    {
        using var scope = kit.Services.CreateScope();
        var entitlements = scope.ServiceProvider.GetRequiredService<ISubscriptionEntitlementService>();
        entitlements.Evict(tenantId);
        return await entitlements.GetAsync(tenantId, Ct);
    }

    private static async Task<string> StatusAsync(WebClient client)
    {
        var json = await client.Http.GetStringAsync(new Uri("/app/billing/status", UriKind.Relative), Ct);
        return JsonDocument.Parse(json).RootElement.GetProperty("state").GetString()!;
    }
}
