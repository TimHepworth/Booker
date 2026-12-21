using Booker.Application.Payments;
using Booker.Infrastructure.Data;

namespace Booker.Infrastructure.Repositories;

public sealed class PaymentRepository(IDatabaseExecutor db) : IPaymentRepository
{
    // ------------------------------------------------------------------ Billing

    public async Task<BillingCustomer> GetBillingCustomerAsync(int tenantId, CancellationToken cancellationToken = default) =>
        await db.QuerySingleAsync(KbProcedures.StripeCustomer.Get, r => new BillingCustomer(r.GetNullableString("StripeCustomerId"), r.GetNullableString("LiveSubscriptionId")),
            new ParameterBuilder().Int("@TenantId", tenantId), cancellationToken).ConfigureAwait(false) ?? new BillingCustomer(null, null);

    public async Task<string> SaveBillingCustomerAsync(int tenantId, string stripeCustomerId, CancellationToken cancellationToken = default) =>
        (await db.QuerySingleAsync(KbProcedures.StripeCustomer.Save, r => r.GetString("StripeCustomerId"),
            new ParameterBuilder().Int("@TenantId", tenantId).VarChar("@StripeCustomerId", stripeCustomerId, 100), cancellationToken).ConfigureAwait(false))!;

    public Task<IReadOnlyList<BillingInvoice>> ListInvoicesAsync(int tenantId, int top, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.BillingInvoice.ListForTenant, r => new BillingInvoice(
            r.GetString("StripeInvoiceId"), r.GetNullableString("InvoiceNumber"), r.GetString("StatusCode"), r.GetDecimal("AmountDue"), r.GetDecimal("AmountPaid"),
            r.GetString("CurrencyCode"), r.GetNullableString("HostedInvoiceUrl"), r.GetNullableString("InvoicePdfUrl"), r.GetNullableUtcDateTime("PeriodStartUtc"),
            r.GetNullableUtcDateTime("PeriodEndUtc"), r.GetUtcDateTime("InvoiceCreatedUtc")),
            new ParameterBuilder().Int("@TenantId", tenantId).Int("@Top", top), cancellationToken);

    public Task SaveInvoiceAsync(StripeInvoiceSnapshot invoice, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        return db.ExecuteNonQueryAsync(KbProcedures.BillingInvoice.Save, new ParameterBuilder()
            .VarChar("@StripeCustomerId", invoice.CustomerId, 100)
            .VarChar("@StripeInvoiceId", invoice.Id, 100)
            .VarChar("@InvoiceNumber", invoice.Number, 100)
            .VarChar("@StatusCode", invoice.Status, 20)
            .Decimal("@AmountDue", invoice.AmountDue, 10, 2)
            .Decimal("@AmountPaid", invoice.AmountPaid, 10, 2)
            .Char("@CurrencyCode", invoice.CurrencyCode, 3)
            .NVarChar("@HostedInvoiceUrl", invoice.HostedInvoiceUrl, 500)
            .NVarChar("@InvoicePdfUrl", invoice.InvoicePdfUrl, 500)
            .DateTime2("@PeriodStartUtc", invoice.PeriodStartUtc)
            .DateTime2("@PeriodEndUtc", invoice.PeriodEndUtc)
            .DateTime2("@InvoiceCreatedUtc", invoice.CreatedUtc), cancellationToken);
    }

    public Task<string?> GetCheckoutPriceAsync(string planCode, string currencyCode, string interval, CancellationToken cancellationToken = default) =>
        db.QuerySingleAsync(KbProcedures.SubscriptionPlanPrice.GetForCheckout, r => r.GetString("StripePriceId"),
            new ParameterBuilder().VarChar("@PlanCode", planCode, 30).Char("@CurrencyCode", currencyCode, 3).VarChar("@BillingInterval", interval, 5),
            cancellationToken);

    public Task SetPlanPriceStripeIdsAsync(
        string planCode, string currencyCode, string interval, string stripePriceId, string? stripeProductId, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.SubscriptionPlanPrice.SetStripeIds, new ParameterBuilder()
            .VarChar("@PlanCode", planCode, 30).Char("@CurrencyCode", currencyCode, 3).VarChar("@BillingInterval", interval, 5)
            .VarChar("@StripePriceId", stripePriceId, 100).VarChar("@StripeProductId", stripeProductId, 100), cancellationToken);

    public async Task<SubscriptionSyncResult> ApplySubscriptionAsync(
        StripeSubscriptionSnapshot subscription, int graceDays, string? stripeEventId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        return (await db.QuerySingleAsync(KbProcedures.TenantSubscription.ApplyStripe, r => new SubscriptionSyncResult(
            r.GetInt32("TenantId"), r.GetInt16("FromPlanId"), r.GetInt16("ToPlanId"), r.GetBoolean("PlanChanged")), new ParameterBuilder()
            .VarChar("@StripeCustomerId", subscription.CustomerId, 100)
            .VarChar("@StripeSubscriptionId", subscription.Id, 100)
            .VarChar("@StripePriceId", subscription.PriceId, 100)
            .VarChar("@StripeStatus", subscription.Status, 30)
            .DateTime2("@CurrentPeriodStartUtc", subscription.CurrentPeriodStartUtc)
            .DateTime2("@CurrentPeriodEndUtc", subscription.CurrentPeriodEndUtc)
            .Bit("@CancelAtPeriodEnd", subscription.CancelAtPeriodEnd)
            .Int("@GraceDays", graceDays)
            .VarChar("@StripeEventId", stripeEventId, 100), cancellationToken).ConfigureAwait(false))!;
    }

    // ------------------------------------------------------------------ Connected accounts

    public Task<ConnectedAccount?> GetConnectedAccountAsync(int tenantId, CancellationToken cancellationToken = default) =>
        db.QuerySingleAsync(KbProcedures.ConnectedAccount.Get, r => new ConnectedAccount(
            r.GetString("StripeAccountId"), r.GetBoolean("ChargesEnabled"), r.GetBoolean("PayoutsEnabled"), r.GetBoolean("DetailsSubmitted"),
            r.GetNullableString("CardPaymentsStatus"), r.GetNullableString("DefaultCurrency"), r.GetNullableString("Country"),
            r.GetNullableUtcDateTime("UpdatedFromStripeUtc")), new ParameterBuilder().Int("@TenantId", tenantId), cancellationToken);

    public async Task<string> SaveConnectedAccountAsync(int tenantId, string stripeAccountId, long? actorUserId, CancellationToken cancellationToken = default) =>
        (await db.QuerySingleAsync(KbProcedures.ConnectedAccount.Save, r => r.GetString("StripeAccountId"), new ParameterBuilder()
            .Int("@TenantId", tenantId).VarChar("@StripeAccountId", stripeAccountId, 100).BigInt("@ActorUserId", actorUserId), cancellationToken).ConfigureAwait(false))!;

    public async Task<int?> UpdateConnectedAccountAsync(ConnectedAccountSnapshot account, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);
        var rows = await db.QueryAsync(KbProcedures.ConnectedAccount.UpdateStatus, r => r.GetInt32("TenantId"), new ParameterBuilder()
            .VarChar("@StripeAccountId", account.Id, 100)
            .Bit("@ChargesEnabled", account.ChargesEnabled)
            .Bit("@PayoutsEnabled", account.PayoutsEnabled)
            .Bit("@DetailsSubmitted", account.DetailsSubmitted)
            .VarChar("@CardPaymentsStatus", account.CardPaymentsStatus, 20)
            .Char("@DefaultCurrency", account.DefaultCurrency, 3)
            .Char("@Country", account.Country, 2), cancellationToken).ConfigureAwait(false);
        return rows.Count == 0 ? null : rows[0];
    }

    // ------------------------------------------------------------------ Webhook inbox

    public async Task<(long Id, bool IsNew)> ReceiveWebhookAsync(StripeWebhookEvent webhookEvent, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(webhookEvent);
        return (await db.QuerySingleAsync(KbProcedures.StripeWebhookEvent.Receive, r => (r.GetInt64("StripeWebhookEventId"), r.GetBoolean("IsNew")), new ParameterBuilder()
            .VarChar("@StripeEventId", webhookEvent.Id, 100)
            .VarChar("@Endpoint", webhookEvent.Endpoint.ToString(), 10)
            .VarChar("@StripeAccountId", webhookEvent.AccountId, 100)
            .VarChar("@EventType", webhookEvent.Type, 100)
            .VarChar("@ObjectType", webhookEvent.ObjectType, 50)
            .VarChar("@ObjectId", webhookEvent.ObjectId, 100)
            .DateTime2("@EventCreatedUtc", webhookEvent.CreatedUtc)
            .VarChar("@ApiVersion", webhookEvent.ApiVersion, 40), cancellationToken).ConfigureAwait(false));
    }

    public Task<IReadOnlyList<WebhookInboxItem>> ClaimWebhooksAsync(int batchSize, int leaseSeconds, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.StripeWebhookEvent.Claim, r => new WebhookInboxItem(
            r.GetInt64("StripeWebhookEventId"), r.GetString("StripeEventId"), Enum.Parse<StripeEndpoint>(r.GetString("Endpoint")), r.GetNullableString("StripeAccountId"),
            r.GetString("EventType"), r.GetNullableString("ObjectType"), r.GetNullableString("ObjectId"), r.GetUtcDateTime("EventCreatedUtc"), r.GetInt32("Attempts")),
            new ParameterBuilder().Int("@BatchSize", batchSize).Int("@LeaseSeconds", leaseSeconds), cancellationToken);

    public Task CompleteWebhookAsync(long stripeWebhookEventId, bool ignored, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.StripeWebhookEvent.Complete, new ParameterBuilder()
            .BigInt("@StripeWebhookEventId", stripeWebhookEventId).VarChar("@ProcessingStatus", ignored ? "Ignored" : "Processed", 12), cancellationToken);

    public Task FailWebhookAsync(long stripeWebhookEventId, string failure, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.StripeWebhookEvent.Fail, new ParameterBuilder()
            .BigInt("@StripeWebhookEventId", stripeWebhookEventId).NVarChar("@Error", failure.Length > 1000 ? failure[..1000] : failure, 1000), cancellationToken);

    // ------------------------------------------------------------------ Customer payments

    public async Task<(long Id, Guid PublicId)> CreateCheckoutAsync(NewPaymentCheckout checkout, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(checkout);
        return await db.QuerySingleAsync(KbProcedures.PaymentCheckout.Create, r => (r.GetInt64("PaymentCheckoutId"), r.GetGuid("PublicId")), new ParameterBuilder()
            .Int("@TenantId", checkout.TenantId)
            .BigInt("@AppointmentId", checkout.AppointmentId)
            .BigInt("@CustomerId", checkout.CustomerId)
            .VarChar("@Kind", checkout.Kind, 10)
            .Decimal("@Amount", checkout.Amount, 10, 2)
            .Char("@CurrencyCode", checkout.CurrencyCode, 3)
            .Decimal("@ApplicationFeeAmount", checkout.ApplicationFeeAmount, 10, 2)
            .VarChar("@StripeAccountId", checkout.StripeAccountId, 100)
            .DateTime2("@ExpiresUtc", checkout.ExpiresUtc), cancellationToken).ConfigureAwait(false);
    }

    public Task SetCheckoutSessionAsync(int tenantId, long paymentCheckoutId, string sessionId, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.PaymentCheckout.SetSession, new ParameterBuilder()
            .Int("@TenantId", tenantId).BigInt("@PaymentCheckoutId", paymentCheckoutId).VarChar("@StripeCheckoutSessionId", sessionId, 200), cancellationToken);

    public Task<PaymentCheckout?> GetCheckoutAsync(int tenantId, long paymentCheckoutId, CancellationToken cancellationToken = default) =>
        db.QuerySingleAsync(KbProcedures.PaymentCheckout.Get, MapCheckout,
            new ParameterBuilder().Int("@TenantId", tenantId).BigInt("@PaymentCheckoutId", paymentCheckoutId), cancellationToken);

    public Task<PaymentCheckout?> GetCheckoutBySessionAsync(string sessionId, CancellationToken cancellationToken = default) =>
        db.QuerySingleAsync(KbProcedures.PaymentCheckout.GetBySession, MapCheckout,
            new ParameterBuilder().VarChar("@StripeCheckoutSessionId", sessionId, 200), cancellationToken);

    public async Task<RecordedPayment> RecordPaymentAsync(
        int tenantId, long paymentCheckoutId, string paymentIntentId, DateTime paidUtc, CancellationToken cancellationToken = default) =>
        (await db.QuerySingleAsync(KbProcedures.PaymentCheckout.RecordPayment, r => new RecordedPayment(
            r.GetInt64("AppointmentPaymentId"), r.GetBoolean("IsNew"), r.GetString("PreviousStatusCode")), new ParameterBuilder()
            .Int("@TenantId", tenantId).BigInt("@PaymentCheckoutId", paymentCheckoutId).VarChar("@StripePaymentIntentId", paymentIntentId, 100)
            .DateTime2("@PaidUtc", paidUtc), cancellationToken).ConfigureAwait(false))!;

    public async Task<bool> SetCheckoutStatusAsync(int tenantId, long paymentCheckoutId, string statusCode, string fromStatusCode, CancellationToken cancellationToken = default) =>
        await db.QuerySingleAsync(KbProcedures.PaymentCheckout.SetStatus, r => r.GetBoolean("Changed"), new ParameterBuilder()
            .Int("@TenantId", tenantId).BigInt("@PaymentCheckoutId", paymentCheckoutId).VarChar("@StatusCode", statusCode, 12)
            .VarChar("@FromStatusCode", fromStatusCode, 12), cancellationToken).ConfigureAwait(false);

    public Task<IReadOnlyList<StaleCheckout>> ListStaleCheckoutsAsync(int batchSize, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.PaymentCheckout.ListStale, r => new StaleCheckout(
            r.GetInt32("TenantId"), r.GetInt64("PaymentCheckoutId"), r.GetString("StripeAccountId"), r.GetNullableString("StripeCheckoutSessionId"),
            r.GetInt64("AppointmentId"), r.GetString("AppointmentStatusCode")), new ParameterBuilder().Int("@BatchSize", batchSize), cancellationToken);

    public Task<IReadOnlyList<AppointmentPayment>> ListPaymentsAsync(int tenantId, int top, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.AppointmentPayment.ListForTenant, MapPayment, new ParameterBuilder().Int("@TenantId", tenantId).Int("@Top", top), cancellationToken);

    public Task<AppointmentPayment?> GetPaymentAsync(int tenantId, long appointmentPaymentId, CancellationToken cancellationToken = default) =>
        db.QuerySingleAsync(KbProcedures.AppointmentPayment.Get, MapPayment,
            new ParameterBuilder().Int("@TenantId", tenantId).BigInt("@AppointmentPaymentId", appointmentPaymentId), cancellationToken);

    public Task<IReadOnlyList<PaymentRefund>> ListRefundsAsync(int tenantId, long appointmentPaymentId, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.PaymentRefund.ListForPayment, r => new PaymentRefund(
            r.GetInt64("PaymentRefundId"), r.GetDecimal("Amount"), r.GetString("StatusCode"), r.GetNullableString("Reason"), r.GetUtcDateTime("CreatedUtc"),
            r.GetNullableUtcDateTime("UpdatedUtc")), new ParameterBuilder().Int("@TenantId", tenantId).BigInt("@AppointmentPaymentId", appointmentPaymentId), cancellationToken);

    public async Task<long> CreateRefundAsync(
        int tenantId, long appointmentPaymentId, decimal amount, string? reason, long? actorUserId, CancellationToken cancellationToken = default) =>
        await db.QuerySingleAsync(KbProcedures.PaymentRefund.Create, r => r.GetInt64("PaymentRefundId"), new ParameterBuilder()
            .Int("@TenantId", tenantId).BigInt("@AppointmentPaymentId", appointmentPaymentId).Decimal("@Amount", amount, 10, 2)
            .NVarChar("@Reason", reason, 200).BigInt("@ActorUserId", actorUserId), cancellationToken).ConfigureAwait(false);

    public Task SetRefundAsync(int tenantId, long paymentRefundId, string? stripeRefundId, string statusCode, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.PaymentRefund.SetStripe, new ParameterBuilder()
            .Int("@TenantId", tenantId).BigInt("@PaymentRefundId", paymentRefundId).VarChar("@StripeRefundId", stripeRefundId, 100)
            .VarChar("@StatusCode", statusCode, 20), cancellationToken);

    public async Task<int?> ApplyRefundAsync(string stripeAccountId, StripeRefundSnapshot refund, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(refund);
        var rows = await db.QueryAsync(KbProcedures.PaymentRefund.ApplyStripe, r => r.GetInt32("TenantId"), new ParameterBuilder()
            .VarChar("@StripeAccountId", stripeAccountId, 100)
            .VarChar("@StripePaymentIntentId", refund.PaymentIntentId, 100)
            .VarChar("@StripeRefundId", refund.Id, 100)
            .Decimal("@Amount", refund.Amount, 10, 2)
            .VarChar("@StatusCode", RefundStatus.FromStripe(refund.Status), 20), cancellationToken).ConfigureAwait(false);
        return rows.Count == 0 ? null : rows[0];
    }

    private static PaymentCheckout MapCheckout(DbRecord r) => new(
        r.GetInt32("TenantId"), r.GetInt64("PaymentCheckoutId"), r.GetGuid("PublicId"), r.GetInt64("AppointmentId"), r.GetInt64("CustomerId"), r.GetString("Kind"),
        r.GetDecimal("Amount"), r.GetString("CurrencyCode"), r.GetDecimal("ApplicationFeeAmount"), r.GetString("StripeAccountId"),
        r.GetNullableString("StripeCheckoutSessionId"), r.GetNullableString("StripePaymentIntentId"), r.GetString("StatusCode"), r.GetUtcDateTime("ExpiresUtc"),
        r.GetUtcDateTime("CreatedUtc"), r.GetNullableUtcDateTime("CompletedUtc"), r.GetString("AppointmentStatusCode"));

    private static AppointmentPayment MapPayment(DbRecord r) => new(
        r.GetInt64("AppointmentPaymentId"), r.GetInt64("AppointmentId"), r.GetString("Kind"), r.GetDecimal("Amount"), r.GetDecimal("RefundedAmount"),
        r.GetString("CurrencyCode"), r.GetString("StatusCode"), r.GetUtcDateTime("PaidUtc"), r.GetString("StripeAccountId"), r.GetString("StripePaymentIntentId"),
        r.GetString("BookingReference"), r.GetUtcDateTime("StartUtc"), r.GetString("TimeZoneId"), r.GetNullableString("CustomerName"));
}
