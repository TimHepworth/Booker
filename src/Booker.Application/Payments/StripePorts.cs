namespace Booker.Application.Payments;

/// <summary>
/// Stripe settings the application needs (ARCHITECTURE §10.3). Keys and webhook secrets stay in Infrastructure and
/// come from environment configuration, never source control.
/// </summary>
public sealed class StripeCommerceOptions
{
    public const string Section = "Stripe";

    /// <summary>True when a Stripe secret key is configured; without one, billing and online payment are off.</summary>
    public bool Enabled { get; set; }

    /// <summary>Platform fee on customer payments, in basis points (spec §24: none by default).</summary>
    public int ApplicationFeeBasisPoints { get; set; }

    /// <summary>Days of full access after a subscription payment fails (PRICING §5).</summary>
    public int GraceDays { get; set; } = 14;

    /// <summary>Country for new connected accounts when the business has none.</summary>
    public string DefaultCountry { get; set; } = "GB";

    /// <summary>
    /// How long a customer's Checkout session stays open. Stripe needs at least 30 minutes; the business's hold on the
    /// time is usually shorter, and when the hold ends the session is closed (ADR-077).
    /// </summary>
    public int CheckoutMinutes { get; set; } = 30;
}

public enum StripeEndpoint
{
    Platform,
    Connect,
}

/// <summary>A verified Stripe event: only its identity. The object it is about is fetched again before any change.</summary>
public sealed record StripeWebhookEvent(
    string Id, string Type, StripeEndpoint Endpoint, string? AccountId, DateTime CreatedUtc, string? ApiVersion, string? ObjectType, string? ObjectId);

/// <summary>The request is not a genuine, recent Stripe event for this endpoint.</summary>
public sealed class StripeSignatureException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>A Stripe call failed (network, configuration or a refusal). The message never holds customer data.</summary>
public sealed class StripeGatewayException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>A page on Stripe to send the person to.</summary>
public sealed record StripeRedirect(string Id, Uri Url);

public sealed record SubscriptionCheckoutRequest(int TenantId, string CustomerId, string PriceId, Uri SuccessUrl, Uri CancelUrl, string IdempotencyKey);

public sealed record CustomerCheckoutRequest(
    string AccountId, int TenantId, long PaymentCheckoutId, long AppointmentId, decimal Amount, string CurrencyCode, decimal ApplicationFeeAmount,
    string Description, string? CustomerEmail, DateTime ExpiresUtc, Uri SuccessUrl, Uri CancelUrl, string IdempotencyKey);

public sealed record StripeSubscriptionSnapshot(
    string Id, string CustomerId, string Status, string PriceId, DateTime? CurrentPeriodStartUtc, DateTime? CurrentPeriodEndUtc, bool CancelAtPeriodEnd);

public sealed record StripeInvoiceSnapshot(
    string Id, string CustomerId, string? Number, string Status, decimal AmountDue, decimal AmountPaid, string CurrencyCode, string? HostedInvoiceUrl,
    string? InvoicePdfUrl, DateTime? PeriodStartUtc, DateTime? PeriodEndUtc, DateTime CreatedUtc);

/// <summary>A Checkout session: Status open, complete or expired; PaymentStatus paid, unpaid or no_payment_required.</summary>
public sealed record StripeCheckoutSnapshot(
    string Id, string Mode, string Status, string PaymentStatus, string? PaymentIntentId, string? SubscriptionId, string? CustomerId,
    decimal? AmountTotal = null, string? CurrencyCode = null);

/// <summary>A Checkout for an SMS credit package on the platform account, with the package's own Stripe price.</summary>
public sealed record CreditCheckoutRequest(
    int TenantId, long PurchaseId, string CustomerId, string PriceId, Uri SuccessUrl, Uri CancelUrl, string IdempotencyKey);

/// <summary>A charge on the platform account: how much of it has been refunded so far, in total.</summary>
public sealed record StripeChargeSnapshot(string Id, string? PaymentIntentId, decimal Amount, decimal AmountRefunded, string CurrencyCode);

public sealed record ConnectedAccountSnapshot(
    string Id, bool ChargesEnabled, bool PayoutsEnabled, bool DetailsSubmitted, string? CardPaymentsStatus, string? DefaultCurrency, string? Country);

/// <summary>A refund: Status pending, succeeded, failed, canceled or requires_action.</summary>
public sealed record StripeRefundSnapshot(string Id, string PaymentIntentId, decimal Amount, string CurrencyCode, string Status);

/// <summary>The SaaS subscription on the platform account (ARCHITECTURE §10).</summary>
public interface IStripeBillingGateway
{
    Task<string> CreateCustomerAsync(int tenantId, string businessName, string? email, string idempotencyKey, CancellationToken cancellationToken = default);

    Task<StripeRedirect> CreateSubscriptionCheckoutAsync(SubscriptionCheckoutRequest request, CancellationToken cancellationToken = default);

    Task<Uri> CreatePortalSessionAsync(string customerId, Uri returnUrl, CancellationToken cancellationToken = default);

    Task<StripeCheckoutSnapshot> GetCheckoutSessionAsync(string sessionId, CancellationToken cancellationToken = default);

    Task<StripeSubscriptionSnapshot> GetSubscriptionAsync(string subscriptionId, CancellationToken cancellationToken = default);

    Task<StripeInvoiceSnapshot> GetInvoiceAsync(string invoiceId, CancellationToken cancellationToken = default);
}

/// <summary>An off-session charge for an automatic SMS top-up, with the card the owner saved for it (spec §29).</summary>
public sealed record OffSessionPaymentRequest(
    int TenantId, long PurchaseId, string CustomerId, string PaymentMethodId, decimal Amount, string CurrencyCode, string IdempotencyKey);

/// <summary>A payment intent: Status succeeded, processing, requires_payment_method, requires_action, canceled ...</summary>
public sealed record StripePaymentIntentSnapshot(string Id, string Status, decimal Amount, decimal AmountReceived, string CurrencyCode, string? ErrorCode);

/// <summary>What a completed setup-mode Checkout saved: the customer and its new card.</summary>
public sealed record StripeSetupResult(string? CustomerId, string? PaymentMethodId);

/// <summary>SMS credit purchases on the platform account (spec §25, §29): one-time payments with a Stripe price per
/// package, and off-session automatic top-ups with a card saved through setup-mode Checkout.</summary>
public interface ICreditPurchaseGateway
{
    Task<StripeRedirect> CreateCreditCheckoutAsync(CreditCheckoutRequest request, CancellationToken cancellationToken = default);

    Task<StripeChargeSnapshot> GetChargeAsync(string chargeId, CancellationToken cancellationToken = default);

    Task<StripeRedirect> CreateSetupCheckoutAsync(
        int tenantId, string customerId, string currencyCode, Uri successUrl, Uri cancelUrl, string idempotencyKey, CancellationToken cancellationToken = default);

    Task<StripeSetupResult> GetSetupResultAsync(string sessionId, CancellationToken cancellationToken = default);

    /// <summary>Charges the saved card without the owner present. A declined card or one that needs authentication
    /// comes back as a payment intent that did not succeed, not as an exception.</summary>
    Task<StripePaymentIntentSnapshot> CreateOffSessionPaymentAsync(OffSessionPaymentRequest request, CancellationToken cancellationToken = default);

    Task<StripePaymentIntentSnapshot> GetPaymentIntentAsync(string paymentIntentId, CancellationToken cancellationToken = default);
}

/// <summary>The business's own Stripe account (Stripe Connect).</summary>
public interface IConnectedAccountGateway
{
    Task<string> CreateAccountAsync(int tenantId, string country, string? email, string idempotencyKey, CancellationToken cancellationToken = default);

    Task<Uri> CreateOnboardingLinkAsync(string accountId, Uri refreshUrl, Uri returnUrl, CancellationToken cancellationToken = default);

    Task<ConnectedAccountSnapshot> GetAccountAsync(string accountId, CancellationToken cancellationToken = default);
}

/// <summary>Customers' payments, taken on the business's account (direct charges).</summary>
public interface ICustomerPaymentGateway
{
    Task<StripeRedirect> CreateCheckoutAsync(CustomerCheckoutRequest request, CancellationToken cancellationToken = default);

    Task<StripeCheckoutSnapshot> GetCheckoutSessionAsync(string accountId, string sessionId, CancellationToken cancellationToken = default);

    Task ExpireCheckoutSessionAsync(string accountId, string sessionId, CancellationToken cancellationToken = default);

    Task<StripeRefundSnapshot> CreateRefundAsync(
        string accountId, string paymentIntentId, decimal amount, string currencyCode, string idempotencyKey, CancellationToken cancellationToken = default);

    Task<StripeRefundSnapshot> GetRefundAsync(string accountId, string refundId, CancellationToken cancellationToken = default);
}

/// <summary>Checks a webhook's signature with the endpoint's own secret and reads the event's identity.</summary>
public interface IStripeWebhookVerifier
{
    /// <exception cref="StripeSignatureException">The signature, its age or the payload is not valid.</exception>
    StripeWebhookEvent Verify(string payload, string? signatureHeader, StripeEndpoint endpoint);
}
