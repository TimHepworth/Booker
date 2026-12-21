using Booker.Application.Entitlements;
using Booker.Domain.Exceptions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Booker.Application.Payments;

/// <summary>
/// The webhook inbox (ARCHITECTURE §10.2): a verified event is stored once by its Stripe id and acknowledged at once;
/// a worker then processes it. Processing fetches the object again from Stripe and applies its current state through
/// an idempotent procedure, so repeated and out-of-order events are harmless (ADR-016).
/// </summary>
public sealed partial class StripeWebhookProcessor(
    IStripeWebhookVerifier verifier,
    IPaymentRepository repository,
    IStripeBillingGateway billing,
    CustomerPaymentService customerPayments,
    Sms.SmsCreditService smsCredits,
    Notifications.SmsAutomationService smsAutomation,
    SubscriptionService subscriptions,
    ISubscriptionEntitlementService entitlements,
    IOptions<StripeCommerceOptions> options,
    ILogger<StripeWebhookProcessor> logger)
{
    /// <summary>Checks the signature and stores the event. Returns false for a repeated delivery.</summary>
    /// <exception cref="StripeSignatureException">Not a genuine, recent event for this endpoint.</exception>
    public async Task<bool> ReceiveAsync(string payload, string? signatureHeader, StripeEndpoint endpoint, CancellationToken cancellationToken = default)
    {
        var webhookEvent = verifier.Verify(payload, signatureHeader, endpoint);
        var (_, isNew) = await repository.ReceiveWebhookAsync(webhookEvent, cancellationToken).ConfigureAwait(false);
        return isNew;
    }

    /// <summary>Processes the events that are due, oldest first. Returns how many were taken.</summary>
    public async Task<int> ProcessPendingAsync(int batchSize = 20, CancellationToken cancellationToken = default)
    {
        var items = await repository.ClaimWebhooksAsync(batchSize, 120, cancellationToken).ConfigureAwait(false);
        foreach (var item in items)
        {
            try
            {
                var handled = await HandleAsync(item, cancellationToken).ConfigureAwait(false);
                await repository.CompleteWebhookAsync(item.StripeWebhookEventId, !handled, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is StripeGatewayException or BookerException or InvalidOperationException)
            {
                LogFailed(logger, exception, item.StripeEventId, item.EventType, item.Attempts);
                await repository.FailWebhookAsync(item.StripeWebhookEventId, exception.GetType().Name + ": " + exception.Message, CancellationToken.None)
                    .ConfigureAwait(false);
            }
        }

        return items.Count;
    }

    private async Task<bool> HandleAsync(WebhookInboxItem item, CancellationToken cancellationToken)
    {
        if (item.ObjectId is not { } objectId)
        {
            return false;
        }

        if (item.Endpoint == StripeEndpoint.Connect)
        {
            var account = item.StripeAccountId;
            if (account is null)
            {
                return false;
            }

            return item.EventType switch
            {
                "account.updated" => await customerPayments.SyncAccountAsync(account, cancellationToken).ConfigureAwait(false) is not null,
                "checkout.session.completed" or "checkout.session.async_payment_succeeded" or "checkout.session.async_payment_failed" or "checkout.session.expired"
                    => await customerPayments.ApplyCheckoutAsync(account, objectId, cancellationToken).ConfigureAwait(false),
                "refund.created" or "refund.updated" or "refund.failed" or "charge.refund.updated"
                    => await customerPayments.ApplyRefundAsync(account, objectId, cancellationToken).ConfigureAwait(false),
                _ => false,
            };
        }

        switch (item.EventType)
        {
            case "checkout.session.completed" or "checkout.session.async_payment_succeeded" or "checkout.session.expired":
                var session = await billing.GetCheckoutSessionAsync(objectId, cancellationToken).ConfigureAwait(false);
                if (session.Mode == "setup")
                {
                    // A card saved for automatic SMS top-ups (spec §29).
                    return item.EventType == "checkout.session.completed" && await smsAutomation.ApplySetupAsync(objectId, cancellationToken).ConfigureAwait(false);
                }

                if (session.Mode == "payment")
                {
                    // SMS credits (spec §25): added only from the session as Stripe reports it now.
                    return await smsCredits.ApplyCheckoutAsync(session, cancellationToken).ConfigureAwait(false);
                }

                if (item.EventType != "checkout.session.completed" || session.Mode != "subscription" || session.SubscriptionId is not { } subscriptionId)
                {
                    return false;
                }

                await ApplySubscriptionAsync(subscriptionId, item.StripeEventId, cancellationToken).ConfigureAwait(false);
                return true;
            case "checkout.session.async_payment_failed":
                return await smsCredits.FailCheckoutAsync(objectId, cancellationToken).ConfigureAwait(false);
            case "payment_intent.succeeded" or "payment_intent.payment_failed" or "payment_intent.canceled":
                return await smsAutomation.ApplyPaymentIntentAsync(objectId, cancellationToken).ConfigureAwait(false);
            case "charge.refunded":
                return await smsCredits.ApplyChargeRefundAsync(objectId, cancellationToken).ConfigureAwait(false);
            case "customer.subscription.created" or "customer.subscription.updated" or "customer.subscription.deleted"
                or "customer.subscription.paused" or "customer.subscription.resumed":
                await ApplySubscriptionAsync(objectId, item.StripeEventId, cancellationToken).ConfigureAwait(false);
                return true;
            case "invoice.created" or "invoice.finalized" or "invoice.paid" or "invoice.payment_failed" or "invoice.payment_succeeded"
                or "invoice.updated" or "invoice.voided" or "invoice.marked_uncollectible":
                var invoice = await billing.GetInvoiceAsync(objectId, cancellationToken).ConfigureAwait(false);
                await repository.SaveInvoiceAsync(invoice, cancellationToken).ConfigureAwait(false);
                return true;
            default:
                return false;
        }
    }

    private async Task ApplySubscriptionAsync(string subscriptionId, string stripeEventId, CancellationToken cancellationToken)
    {
        var subscription = await billing.GetSubscriptionAsync(subscriptionId, cancellationToken).ConfigureAwait(false);
        var result = await repository.ApplySubscriptionAsync(subscription, options.Value.GraceDays, stripeEventId, cancellationToken).ConfigureAwait(false);
        entitlements.Evict(result.TenantId);

        // A subscription that has ended may find the business already on the fallback plan (its grace period ran
        // out first), so the plan does not "change" here; the limits are applied all the same (ADR-072, ADR-075).
        if (result.PlanChanged || subscription.Status is not ("active" or "trialing" or "past_due"))
        {
            await subscriptions.ApplyLimitsAsync(result.TenantId, null, cancellationToken).ConfigureAwait(false);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Stripe event {EventId} ({EventType}) failed on attempt {Attempt}; it will be retried.")]
    private static partial void LogFailed(ILogger logger, Exception exception, string eventId, string eventType, int attempt);
}
