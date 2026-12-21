using Booker.Application.Payments;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Booker.Application.Notifications;

/// <summary>
/// The background steps of SMS messaging (spec §27–§30), run by the notification worker: turn booking events into
/// messages, plan reminders, raise low-balance alerts, start automatic top-ups, send what is due and settle what the
/// provider billed. Each step is a stored procedure or the dispatcher; all are safe to repeat.
/// </summary>
public sealed partial class SmsAutomationService(
    INotificationRepository repository,
    NotificationDispatcher dispatcher,
    ICreditPurchaseGateway stripe,
    IOptions<NotificationOptions> options,
    IOptions<StripeCommerceOptions> stripeOptions,
    ILogger<SmsAutomationService> logger)
{
    /// <summary>
    /// One full pass. Returns the number of notifications sent or settled, for logging and tests. The worker runs it
    /// for every business; <paramref name="onlyTenantId"/> keeps a pass to one business (tests, support).
    /// </summary>
    public async Task<int> RunOnceAsync(int? onlyTenantId = null, CancellationToken cancellationToken = default)
    {
        while (await repository.ScheduleFromOutboxAsync(200, onlyTenantId, cancellationToken).ConfigureAwait(false) == 200)
        {
            // Keep going while whole batches come back.
        }

        await repository.PlanRemindersAsync(options.Value.ReminderHorizonMinutes, onlyTenantId, cancellationToken).ConfigureAwait(false);
        await repository.EvaluateLowBalanceAsync(onlyTenantId, cancellationToken).ConfigureAwait(false);
        await StartAutoTopUpsAsync(onlyTenantId, cancellationToken).ConfigureAwait(false);

        var handled = 0;
        int taken;
        while ((taken = await dispatcher.DispatchDueAsync(20, onlyTenantId, cancellationToken).ConfigureAwait(false)) > 0)
        {
            handled += taken;
        }

        // A send may have taken the balance below a threshold: alert in the same pass.
        if (handled > 0 && await repository.EvaluateLowBalanceAsync(onlyTenantId, cancellationToken).ConfigureAwait(false) > 0)
        {
            handled += await dispatcher.DispatchDueAsync(20, onlyTenantId, cancellationToken).ConfigureAwait(false);
        }

        return handled + await dispatcher.CheckUnsettledAsync(50, onlyTenantId, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Charges the automatic top-ups that are due on the owner's saved card, off-session (spec §29). Credits are added
    /// only by the payment_intent.succeeded webhook. A declined card or one needing authentication pauses automatic
    /// top-up and emails the owners; Stripe being unreachable closes the attempt so the next pass can try again.
    /// </summary>
    public async Task<int> StartAutoTopUpsAsync(int? onlyTenantId = null, CancellationToken cancellationToken = default)
    {
        if (!stripeOptions.Value.Enabled)
        {
            return 0;
        }

        var started = await repository.BeginAutoTopUpsAsync(20, onlyTenantId, cancellationToken).ConfigureAwait(false);
        foreach (var topUp in started)
        {
            try
            {
                var intent = await stripe.CreateOffSessionPaymentAsync(new OffSessionPaymentRequest(
                    topUp.TenantId, topUp.PurchaseId, topUp.StripeCustomerId, topUp.StripePaymentMethodId, topUp.Amount, topUp.CurrencyCode,
                    $"kb-autotopup-{topUp.TenantId}-{topUp.PurchaseId}"), cancellationToken).ConfigureAwait(false);
                await repository.SetPurchasePaymentIntentAsync(topUp.TenantId, topUp.PurchaseId, intent.Id, cancellationToken).ConfigureAwait(false);
                if (intent.Status is "requires_payment_method" or "requires_action" or "canceled")
                {
                    await repository.FailPaymentIntentAsync(intent.Id, intent.ErrorCode ?? intent.Status, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (StripeGatewayException exception)
            {
                LogTopUpFailed(logger, exception, topUp.TenantId);
                await repository.AbandonPurchaseAsync(topUp.TenantId, topUp.PurchaseId, CancellationToken.None).ConfigureAwait(false);
            }
        }

        return started.Count;
    }

    /// <summary>A verified payment_intent.* webhook on the platform account: adds or refuses an automatic top-up.</summary>
    public async Task<bool> ApplyPaymentIntentAsync(string paymentIntentId, CancellationToken cancellationToken = default)
    {
        var intent = await stripe.GetPaymentIntentAsync(paymentIntentId, cancellationToken).ConfigureAwait(false);
        switch (intent.Status)
        {
            case "succeeded":
                return await repository.CompletePaymentIntentAsync(intent.Id, intent.AmountReceived, intent.CurrencyCode, cancellationToken).ConfigureAwait(false)
                    is not null;
            case "requires_payment_method" or "canceled":
                return await repository.FailPaymentIntentAsync(intent.Id, intent.ErrorCode ?? intent.Status, cancellationToken).ConfigureAwait(false) is not null;
            default:
                return true; // processing: a later event finishes it
        }
    }

    /// <summary>A completed setup-mode Checkout: the card is saved for automatic top-ups.</summary>
    public async Task<bool> ApplySetupAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        var setup = await stripe.GetSetupResultAsync(sessionId, cancellationToken).ConfigureAwait(false);
        if (setup.CustomerId is not { } customer || setup.PaymentMethodId is not { } method)
        {
            return false;
        }

        return await repository.SetAutoTopUpPaymentMethodAsync(customer, method, cancellationToken).ConfigureAwait(false) is not null;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "An automatic SMS top-up for tenant {TenantId} could not be started; the next pass tries again.")]
    private static partial void LogTopUpFailed(ILogger logger, Exception exception, int tenantId);
}

