using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Booker.Application.Payments;

namespace Booker.IntegrationTests;

/// <summary>
/// Stripe for the test suite: holds customers, subscriptions, invoices, connected accounts, Checkout sessions and
/// refunds in memory and answers the three gateway ports as Stripe would. Tests change its state, then send a
/// signed webhook, exactly as Stripe does: the application fetches the object again and acts on what it finds.
/// The live API is exercised separately with test keys and the Stripe CLI (docs/STRIPE_TESTING.md).
/// </summary>
public sealed class FakeStripe : IStripeBillingGateway, IConnectedAccountGateway, ICustomerPaymentGateway, ICreditPurchaseGateway
{
    public const string PlatformSecret = "whsec_test_platform_0123456789";
    public const string ConnectSecret = "whsec_test_connect_0123456789";

    private readonly ConcurrentDictionary<string, string> _byIdempotencyKey = new(StringComparer.Ordinal);

    public ConcurrentDictionary<string, (int TenantId, string Name, string? Email)> Customers { get; } = new(StringComparer.Ordinal);

    public ConcurrentDictionary<string, SubscriptionCheckoutRequest> SubscriptionCheckouts { get; } = new(StringComparer.Ordinal);

    public ConcurrentDictionary<string, StripeCheckoutSnapshot> PlatformSessions { get; } = new(StringComparer.Ordinal);

    public ConcurrentDictionary<string, StripeSubscriptionSnapshot> Subscriptions { get; } = new(StringComparer.Ordinal);

    public ConcurrentDictionary<string, StripeInvoiceSnapshot> Invoices { get; } = new(StringComparer.Ordinal);

    public ConcurrentDictionary<string, ConnectedAccountSnapshot> Accounts { get; } = new(StringComparer.Ordinal);

    public ConcurrentDictionary<string, (CustomerCheckoutRequest Request, StripeCheckoutSnapshot Session)> CustomerSessions { get; } = new(StringComparer.Ordinal);

    public ConcurrentDictionary<string, (string AccountId, StripeRefundSnapshot Refund)> Refunds { get; } = new(StringComparer.Ordinal);

    public ConcurrentBag<string> PortalCustomers { get; } = [];

    /// <summary>The status the next refunds get (Stripe answers card refunds with succeeded or pending).</summary>
    public string RefundStatusOnCreate { get; set; } = "succeeded";

    /// <summary>Payment intents whose refunds Stripe refuses.</summary>
    public ConcurrentDictionary<string, bool> RefusedRefunds { get; } = new(StringComparer.Ordinal);

    public static string NewId(string prefix) => prefix + "_test_" + Guid.NewGuid().ToString("N")[..18];

    // --- Platform billing ---------------------------------------------------------------------------------------

    public Task<string> CreateCustomerAsync(int tenantId, string businessName, string? email, string idempotencyKey, CancellationToken cancellationToken = default)
    {
        var id = _byIdempotencyKey.GetOrAdd(idempotencyKey, _ => NewId("cus"));
        Customers[id] = (tenantId, businessName, email);
        return Task.FromResult(id);
    }

    public Task<StripeRedirect> CreateSubscriptionCheckoutAsync(SubscriptionCheckoutRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var id = _byIdempotencyKey.GetOrAdd(request.IdempotencyKey, _ => NewId("cs"));
        SubscriptionCheckouts[id] = request;
        PlatformSessions.TryAdd(id, new StripeCheckoutSnapshot(id, "subscription", "open", "unpaid", null, null, request.CustomerId));
        return Task.FromResult(new StripeRedirect(id, new Uri("https://checkout.stripe.com/c/pay/" + id)));
    }

    public Task<Uri> CreatePortalSessionAsync(string customerId, Uri returnUrl, CancellationToken cancellationToken = default)
    {
        PortalCustomers.Add(customerId);
        return Task.FromResult(new Uri("https://billing.stripe.com/p/session/" + NewId("bps")));
    }

    public Task<StripeCheckoutSnapshot> GetCheckoutSessionAsync(string sessionId, CancellationToken cancellationToken = default) =>
        PlatformSessions.TryGetValue(sessionId, out var session) ? Task.FromResult(session) : throw Missing("checkout session");

    public Task<StripeSubscriptionSnapshot> GetSubscriptionAsync(string subscriptionId, CancellationToken cancellationToken = default) =>
        Subscriptions.TryGetValue(subscriptionId, out var subscription) ? Task.FromResult(subscription) : throw Missing("subscription");

    public Task<StripeInvoiceSnapshot> GetInvoiceAsync(string invoiceId, CancellationToken cancellationToken = default) =>
        Invoices.TryGetValue(invoiceId, out var invoice) ? Task.FromResult(invoice) : throw Missing("invoice");

    /// <summary>The customer pays in Checkout: Stripe creates an active subscription for the price.</summary>
    public StripeSubscriptionSnapshot CompleteSubscriptionCheckout(string sessionId, string status = "active")
    {
        var request = SubscriptionCheckouts[sessionId];
        var subscription = SetSubscription(NewId("sub"), request.CustomerId, request.PriceId, status);
        PlatformSessions[sessionId] = new StripeCheckoutSnapshot(sessionId, "subscription", "complete", "paid", null, subscription.Id, request.CustomerId);
        return subscription;
    }

    public StripeSubscriptionSnapshot SetSubscription(string id, string customerId, string priceId, string status, bool cancelAtPeriodEnd = false)
    {
        var start = DateTime.UtcNow.Date;
        var subscription = new StripeSubscriptionSnapshot(id, customerId, status, priceId, start, start.AddMonths(1), cancelAtPeriodEnd);
        Subscriptions[id] = subscription;
        return subscription;
    }

    public StripeInvoiceSnapshot SetInvoice(string customerId, string status, decimal amount, string? id = null)
    {
        id ??= NewId("in");
        var now = DateTime.UtcNow;
        var invoice = new StripeInvoiceSnapshot(id, customerId, "KB-" + id[^6..].ToUpperInvariant(), status, amount, status == "paid" ? amount : 0, "GBP",
            "https://invoice.stripe.com/i/" + id, "https://pay.stripe.com/invoice/" + id + "/pdf", now.Date, now.Date.AddMonths(1), new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc));
        Invoices[id] = invoice;
        return invoice;
    }

    // --- Connect ------------------------------------------------------------------------------------------------

    public Task<string> CreateAccountAsync(int tenantId, string country, string? email, string idempotencyKey, CancellationToken cancellationToken = default)
    {
        var id = _byIdempotencyKey.GetOrAdd(idempotencyKey, _ => NewId("acct"));
        Accounts.TryAdd(id, new ConnectedAccountSnapshot(id, false, false, false, "inactive", "gbp", country));
        return Task.FromResult(id);
    }

    public Task<Uri> CreateOnboardingLinkAsync(string accountId, Uri refreshUrl, Uri returnUrl, CancellationToken cancellationToken = default) =>
        Task.FromResult(new Uri("https://connect.stripe.com/setup/s/" + accountId));

    public Task<ConnectedAccountSnapshot> GetAccountAsync(string accountId, CancellationToken cancellationToken = default) =>
        Accounts.TryGetValue(accountId, out var account) ? Task.FromResult(account) : throw Missing("account");

    /// <summary>The owner finishes onboarding and Stripe turns card payments on.</summary>
    public void MakeReady(string accountId) =>
        Accounts[accountId] = new ConnectedAccountSnapshot(accountId, true, true, true, "active", "gbp", "GB");

    // --- Customer payments (direct charges on the connected account) ---------------------------------------------

    public Task<StripeRedirect> CreateCheckoutAsync(CustomerCheckoutRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Accounts.TryGetValue(request.AccountId, out var account) || !account.ChargesEnabled)
        {
            throw new StripeGatewayException("invalid_request_error/account_invalid");
        }

        var id = _byIdempotencyKey.GetOrAdd(request.IdempotencyKey, _ => NewId("cs"));
        CustomerSessions.TryAdd(id, (request, new StripeCheckoutSnapshot(id, "payment", "open", "unpaid", null, null, null)));
        return Task.FromResult(new StripeRedirect(id, new Uri("https://checkout.stripe.com/c/pay/" + id)));
    }

    public Task<StripeCheckoutSnapshot> GetCheckoutSessionAsync(string accountId, string sessionId, CancellationToken cancellationToken = default) =>
        CustomerSessions.TryGetValue(sessionId, out var entry) && entry.Request.AccountId == accountId
            ? Task.FromResult(entry.Session)
            : throw Missing("checkout session");

    public Task ExpireCheckoutSessionAsync(string accountId, string sessionId, CancellationToken cancellationToken = default)
    {
        if (!CustomerSessions.TryGetValue(sessionId, out var entry) || entry.Request.AccountId != accountId)
        {
            throw Missing("checkout session");
        }

        if (entry.Session.Status != "open")
        {
            // Stripe refuses to expire a session that is no longer open.
            throw new StripeGatewayException("invalid_request_error/checkout_session_not_open");
        }

        CustomerSessions[sessionId] = entry with { Session = entry.Session with { Status = "expired" } };
        return Task.CompletedTask;
    }

    /// <summary>The customer pays: the session completes with a payment intent.</summary>
    public string Pay(string sessionId)
    {
        var entry = CustomerSessions[sessionId];
        var intent = entry.Session.PaymentIntentId ?? NewId("pi");
        CustomerSessions[sessionId] = entry with { Session = entry.Session with { Status = "complete", PaymentStatus = "paid", PaymentIntentId = intent } };
        return intent;
    }

    /// <summary>The session times out on Stripe's side without a payment.</summary>
    public void Expire(string sessionId)
    {
        var entry = CustomerSessions[sessionId];
        CustomerSessions[sessionId] = entry with { Session = entry.Session with { Status = "expired" } };
    }

    public Task<StripeRefundSnapshot> CreateRefundAsync(
        string accountId, string paymentIntentId, decimal amount, string currencyCode, string idempotencyKey, CancellationToken cancellationToken = default)
    {
        if (RefusedRefunds.ContainsKey(paymentIntentId))
        {
            throw new StripeGatewayException("invalid_request_error/charge_disputed");
        }

        var id = _byIdempotencyKey.GetOrAdd(idempotencyKey, _ => NewId("re"));
        var refund = Refunds.GetOrAdd(id, _ => (accountId, new StripeRefundSnapshot(id, paymentIntentId, amount, currencyCode, RefundStatusOnCreate))).Refund;
        return Task.FromResult(refund);
    }

    public Task<StripeRefundSnapshot> GetRefundAsync(string accountId, string refundId, CancellationToken cancellationToken = default) =>
        Refunds.TryGetValue(refundId, out var entry) && entry.AccountId == accountId ? Task.FromResult(entry.Refund) : throw Missing("refund");

    /// <summary>A refund made in the business's Stripe dashboard, which KeyBooker learns of by webhook.</summary>
    public StripeRefundSnapshot DashboardRefund(string accountId, string paymentIntentId, decimal amount, string status = "succeeded")
    {
        var refund = new StripeRefundSnapshot(NewId("re"), paymentIntentId, amount, "GBP", status);
        Refunds[refund.Id] = (accountId, refund);
        return refund;
    }

    public void SetRefundStatus(string refundId, string status)
    {
        var entry = Refunds[refundId];
        Refunds[refundId] = entry with { Refund = entry.Refund with { Status = status } };
    }

    public IEnumerable<CustomerCheckoutRequest> CheckoutsFor(int tenantId) =>
        CustomerSessions.Values.Where(e => e.Request.TenantId == tenantId).Select(e => e.Request);

    public string SessionFor(long paymentCheckoutId, int tenantId) =>
        CustomerSessions.Single(e => e.Value.Request.TenantId == tenantId && e.Value.Request.PaymentCheckoutId == paymentCheckoutId).Key;

    // --- SMS credits (platform, payment mode) ---------------------------------------------------------------------

    public ConcurrentDictionary<string, CreditCheckoutRequest> CreditCheckouts { get; } = new(StringComparer.Ordinal);

    public ConcurrentDictionary<string, StripeChargeSnapshot> Charges { get; } = new(StringComparer.Ordinal);

    public Task<StripeRedirect> CreateCreditCheckoutAsync(CreditCheckoutRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var id = _byIdempotencyKey.GetOrAdd(request.IdempotencyKey, _ => NewId("cs"));
        CreditCheckouts[id] = request;
        PlatformSessions.TryAdd(id, new StripeCheckoutSnapshot(id, "payment", "open", "unpaid", null, null, request.CustomerId));
        return Task.FromResult(new StripeRedirect(id, new Uri("https://checkout.stripe.com/c/pay/" + id)));
    }

    public Task<StripeChargeSnapshot> GetChargeAsync(string chargeId, CancellationToken cancellationToken = default) =>
        Charges.TryGetValue(chargeId, out var charge) ? Task.FromResult(charge) : throw Missing("charge");

    /// <summary>The business pays for a credit package: the session completes with the amount Stripe charged.</summary>
    public string PayCredits(string sessionId, decimal amount, string currencyCode = "GBP", string paymentStatus = "paid")
    {
        var session = PlatformSessions[sessionId];
        var intent = session.PaymentIntentId ?? NewId("pi");
        PlatformSessions[sessionId] = session with
        {
            Status = "complete", PaymentStatus = paymentStatus, PaymentIntentId = intent, AmountTotal = amount, CurrencyCode = currencyCode,
        };
        if (!Charges.Values.Any(c => c.PaymentIntentId == intent))
        {
            var charge = new StripeChargeSnapshot(NewId("ch"), intent, amount, 0m, currencyCode);
            Charges[charge.Id] = charge;
        }

        return intent;
    }

    /// <summary>The credit Checkout times out on Stripe's side without a payment.</summary>
    public void ExpireCredits(string sessionId) => PlatformSessions[sessionId] = PlatformSessions[sessionId] with { Status = "expired" };

    /// <summary>A refund on a credit purchase's charge, as made in KeyBooker's Stripe dashboard. Returns the charge id.</summary>
    public string RefundCharge(string paymentIntentId, decimal totalRefunded)
    {
        var charge = Charges.Values.Single(c => c.PaymentIntentId == paymentIntentId);
        Charges[charge.Id] = charge with { AmountRefunded = totalRefunded };
        return charge.Id;
    }

    public string CreditSessionFor(long purchaseId, int tenantId) =>
        CreditCheckouts.Single(e => e.Value.TenantId == tenantId && e.Value.PurchaseId == purchaseId).Key;

    // --- Automatic SMS top-up: saved card and off-session payments ------------------------------------------------

    public ConcurrentDictionary<string, (int TenantId, string CustomerId)> SetupCheckouts { get; } = new(StringComparer.Ordinal);

    public ConcurrentDictionary<string, StripeSetupResult> SetupResults { get; } = new(StringComparer.Ordinal);

    public ConcurrentDictionary<string, StripePaymentIntentSnapshot> PaymentIntents { get; } = new(StringComparer.Ordinal);

    public ConcurrentBag<OffSessionPaymentRequest> OffSessionRequests { get; } = [];

    /// <summary>What the next off-session charge does: succeeded, processing, requires_action or requires_payment_method.</summary>
    public string OffSessionOutcome { get; set; } = "processing";

    /// <summary>When set, the next off-session charge cannot reach Stripe.</summary>
    public bool OffSessionUnreachable { get; set; }

    public Task<StripeRedirect> CreateSetupCheckoutAsync(
        int tenantId, string customerId, string currencyCode, Uri successUrl, Uri cancelUrl, string idempotencyKey, CancellationToken cancellationToken = default)
    {
        var id = _byIdempotencyKey.GetOrAdd(idempotencyKey, _ => NewId("cs"));
        SetupCheckouts[id] = (tenantId, customerId);
        PlatformSessions.TryAdd(id, new StripeCheckoutSnapshot(id, "setup", "open", "no_payment_required", null, null, customerId));
        return Task.FromResult(new StripeRedirect(id, new Uri("https://checkout.stripe.com/c/setup/" + id)));
    }

    public Task<StripeSetupResult> GetSetupResultAsync(string sessionId, CancellationToken cancellationToken = default) =>
        Task.FromResult(SetupResults.TryGetValue(sessionId, out var result)
            ? result
            : new StripeSetupResult(SetupCheckouts.TryGetValue(sessionId, out var setup) ? setup.CustomerId : null, null));

    /// <summary>The owner finishes the setup Checkout: a card is saved. Returns the payment method id.</summary>
    public string CompleteSetup(string sessionId)
    {
        var method = NewId("pm");
        PlatformSessions[sessionId] = PlatformSessions[sessionId] with { Status = "complete" };
        SetupResults[sessionId] = new StripeSetupResult(SetupCheckouts[sessionId].CustomerId, method);
        return method;
    }

    public string SetupSessionFor(int tenantId) => SetupCheckouts.Single(e => e.Value.TenantId == tenantId).Key;

    public Task<StripePaymentIntentSnapshot> CreateOffSessionPaymentAsync(OffSessionPaymentRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (OffSessionUnreachable)
        {
            throw new StripeGatewayException("Stripe could not be reached.");
        }

        var id = _byIdempotencyKey.GetOrAdd(request.IdempotencyKey, _ => NewId("pi"));
        OffSessionRequests.Add(request);
        var declined = OffSessionOutcome is "requires_payment_method" or "requires_action";
        var intent = PaymentIntents.GetOrAdd(id, _ => new StripePaymentIntentSnapshot(
            id, OffSessionOutcome, request.Amount, OffSessionOutcome == "succeeded" ? request.Amount : 0m, request.CurrencyCode,
            declined ? (OffSessionOutcome == "requires_action" ? "authentication_required" : "card_declined") : null));
        return Task.FromResult(intent);
    }

    public Task<StripePaymentIntentSnapshot> GetPaymentIntentAsync(string paymentIntentId, CancellationToken cancellationToken = default) =>
        PaymentIntents.TryGetValue(paymentIntentId, out var intent) ? Task.FromResult(intent) : throw Missing("payment_intent");

    /// <summary>Stripe finishes a processing payment intent (succeeded, or requires_payment_method when declined).</summary>
    public void SettlePaymentIntent(string paymentIntentId, string status)
    {
        var intent = PaymentIntents[paymentIntentId];
        PaymentIntents[paymentIntentId] = intent with
        {
            Status = status, AmountReceived = status == "succeeded" ? intent.Amount : 0m, ErrorCode = status == "succeeded" ? null : "card_declined",
        };
    }

    private static StripeGatewayException Missing(string what) => new("invalid_request_error/resource_missing: " + what);

    // --- Webhooks -------------------------------------------------------------------------------------------------

    /// <summary>An event as Stripe sends it: identity, type, account (Connect) and the object it concerns.</summary>
    public static string Event(string type, string objectType, string objectId, string? account = null, string? id = null, DateTimeOffset? created = null)
    {
        var body = new Dictionary<string, object?>
        {
            ["id"] = id ?? NewId("evt"),
            ["object"] = "event",
            ["api_version"] = "2025-09-30.clover",
            ["created"] = (created ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds(),
            ["type"] = type,
            ["livemode"] = false,
            ["data"] = new Dictionary<string, object?> { ["object"] = new Dictionary<string, object?> { ["id"] = objectId, ["object"] = objectType } },
        };
        if (account is not null)
        {
            body["account"] = account;
        }

        return JsonSerializer.Serialize(body);
    }

    /// <summary>The Stripe-Signature header: t=timestamp,v1=HMAC-SHA256(secret, "t.payload").</summary>
    public static string Sign(string payload, string secret, DateTimeOffset? at = null)
    {
        var timestamp = (at ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(timestamp + "." + payload));
        return $"t={timestamp},v1={Convert.ToHexStringLower(hash)}";
    }
}
