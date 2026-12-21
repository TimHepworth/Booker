namespace Booker.Application.Payments;

/// <summary>The business as a Stripe customer of the platform, and its live Stripe subscription if any.</summary>
public sealed record BillingCustomer(string? StripeCustomerId, string? LiveSubscriptionId);

/// <summary>The business's Stripe Connect account as last fetched from Stripe.</summary>
public sealed record ConnectedAccount(
    string StripeAccountId, bool ChargesEnabled, bool PayoutsEnabled, bool DetailsSubmitted, string? CardPaymentsStatus, string? DefaultCurrency,
    string? Country, DateTime? UpdatedFromStripeUtc)
{
    /// <summary>Spec §24: check the account's capabilities before taking payments.</summary>
    public bool CanAcceptPayments => ChargesEnabled && CardPaymentsStatus == "active";
}

public sealed record BillingInvoice(
    string StripeInvoiceId, string? Number, string StatusCode, decimal AmountDue, decimal AmountPaid, string CurrencyCode, string? HostedInvoiceUrl,
    string? InvoicePdfUrl, DateTime? PeriodStartUtc, DateTime? PeriodEndUtc, DateTime CreatedUtc);

public static class CheckoutStatus
{
    public const string Pending = nameof(Pending);
    public const string Paid = nameof(Paid);
    public const string Expired = nameof(Expired);
    public const string Failed = nameof(Failed);
    public const string Cancelled = nameof(Cancelled);
    public const string Refunded = nameof(Refunded);
}

/// <summary>A customer's payment for a held appointment, through a Stripe Checkout session.</summary>
public sealed record PaymentCheckout(
    int TenantId, long PaymentCheckoutId, Guid PublicId, long AppointmentId, long CustomerId, string Kind, decimal Amount, string CurrencyCode,
    decimal ApplicationFeeAmount, string StripeAccountId, string? StripeCheckoutSessionId, string? StripePaymentIntentId, string StatusCode,
    DateTime ExpiresUtc, DateTime CreatedUtc, DateTime? CompletedUtc, string AppointmentStatusCode);

public sealed record NewPaymentCheckout(
    int TenantId, long AppointmentId, long CustomerId, string Kind, decimal Amount, string CurrencyCode, decimal ApplicationFeeAmount,
    string StripeAccountId, DateTime ExpiresUtc);

public sealed record RecordedPayment(long AppointmentPaymentId, bool IsNew, string PreviousStatusCode);

public sealed record StaleCheckout(int TenantId, long PaymentCheckoutId, string StripeAccountId, string? StripeCheckoutSessionId, long AppointmentId, string AppointmentStatusCode);

/// <summary>Money received for an appointment.</summary>
public sealed record AppointmentPayment(
    long AppointmentPaymentId, long AppointmentId, string Kind, decimal Amount, decimal RefundedAmount, string CurrencyCode, string StatusCode,
    DateTime PaidUtc, string StripeAccountId, string StripePaymentIntentId, string BookingReference, DateTime StartUtc, string TimeZoneId,
    string? CustomerName)
{
    public decimal Refundable => Amount - RefundedAmount;
}

public sealed record PaymentRefund(long PaymentRefundId, decimal Amount, string StatusCode, string? Reason, DateTime CreatedUtc, DateTime? UpdatedUtc);

public sealed record SubscriptionSyncResult(int TenantId, short FromPlanId, short ToPlanId, bool PlanChanged);

public sealed record WebhookInboxItem(
    long StripeWebhookEventId, string StripeEventId, StripeEndpoint Endpoint, string? StripeAccountId, string EventType, string? ObjectType,
    string? ObjectId, DateTime EventCreatedUtc, int Attempts);

/// <summary>Stored procedures for Stripe commerce (Phase 10).</summary>
public interface IPaymentRepository
{
    Task<BillingCustomer> GetBillingCustomerAsync(int tenantId, CancellationToken cancellationToken = default);

    Task<string> SaveBillingCustomerAsync(int tenantId, string stripeCustomerId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<BillingInvoice>> ListInvoicesAsync(int tenantId, int top, CancellationToken cancellationToken = default);

    Task SaveInvoiceAsync(StripeInvoiceSnapshot invoice, CancellationToken cancellationToken = default);

    Task<string?> GetCheckoutPriceAsync(string planCode, string currencyCode, string interval, CancellationToken cancellationToken = default);

    Task SetPlanPriceStripeIdsAsync(string planCode, string currencyCode, string interval, string stripePriceId, string? stripeProductId, CancellationToken cancellationToken = default);

    Task<SubscriptionSyncResult> ApplySubscriptionAsync(StripeSubscriptionSnapshot subscription, int graceDays, string? stripeEventId, CancellationToken cancellationToken = default);

    Task<ConnectedAccount?> GetConnectedAccountAsync(int tenantId, CancellationToken cancellationToken = default);

    Task<string> SaveConnectedAccountAsync(int tenantId, string stripeAccountId, long? actorUserId, CancellationToken cancellationToken = default);

    Task<int?> UpdateConnectedAccountAsync(ConnectedAccountSnapshot account, CancellationToken cancellationToken = default);

    Task<(long Id, bool IsNew)> ReceiveWebhookAsync(StripeWebhookEvent webhookEvent, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<WebhookInboxItem>> ClaimWebhooksAsync(int batchSize, int leaseSeconds, CancellationToken cancellationToken = default);

    Task CompleteWebhookAsync(long stripeWebhookEventId, bool ignored, CancellationToken cancellationToken = default);

    Task FailWebhookAsync(long stripeWebhookEventId, string failure, CancellationToken cancellationToken = default);

    Task<(long Id, Guid PublicId)> CreateCheckoutAsync(NewPaymentCheckout checkout, CancellationToken cancellationToken = default);

    Task SetCheckoutSessionAsync(int tenantId, long paymentCheckoutId, string sessionId, CancellationToken cancellationToken = default);

    Task<PaymentCheckout?> GetCheckoutAsync(int tenantId, long paymentCheckoutId, CancellationToken cancellationToken = default);

    Task<PaymentCheckout?> GetCheckoutBySessionAsync(string sessionId, CancellationToken cancellationToken = default);

    Task<RecordedPayment> RecordPaymentAsync(int tenantId, long paymentCheckoutId, string paymentIntentId, DateTime paidUtc, CancellationToken cancellationToken = default);

    Task<bool> SetCheckoutStatusAsync(int tenantId, long paymentCheckoutId, string statusCode, string fromStatusCode, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<StaleCheckout>> ListStaleCheckoutsAsync(int batchSize, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AppointmentPayment>> ListPaymentsAsync(int tenantId, int top, CancellationToken cancellationToken = default);

    Task<AppointmentPayment?> GetPaymentAsync(int tenantId, long appointmentPaymentId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PaymentRefund>> ListRefundsAsync(int tenantId, long appointmentPaymentId, CancellationToken cancellationToken = default);

    Task<long> CreateRefundAsync(int tenantId, long appointmentPaymentId, decimal amount, string? reason, long? actorUserId, CancellationToken cancellationToken = default);

    Task SetRefundAsync(int tenantId, long paymentRefundId, string? stripeRefundId, string statusCode, CancellationToken cancellationToken = default);

    Task<int?> ApplyRefundAsync(string stripeAccountId, StripeRefundSnapshot refund, CancellationToken cancellationToken = default);
}

/// <summary>Stripe's refund states in Booker's spelling.</summary>
public static class RefundStatus
{
    public static string FromStripe(string status) => status switch
    {
        "succeeded" => "Succeeded",
        "failed" => "Failed",
        "canceled" => "Canceled",
        "requires_action" => "RequiresAction",
        _ => "Pending",
    };
}
