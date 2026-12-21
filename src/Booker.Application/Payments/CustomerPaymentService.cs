using Booker.Application.Booking;
using Booker.Domain.Booking;
using Booker.Domain.Exceptions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Booker.Application.Payments;

/// <summary>
/// Customers' payments to the business through Stripe Connect (spec §24): the business's account and its
/// capabilities, a Checkout session for a held appointment, the outcome of that payment, and refunds. The business is
/// the merchant (direct charges); the platform fee is configurable and none by default.
/// </summary>
public sealed partial class CustomerPaymentService(
    IPaymentRepository repository,
    IConnectedAccountGateway accounts,
    ICustomerPaymentGateway payments,
    AppointmentBookingService engine,
    IOptions<StripeCommerceOptions> options,
    TimeProvider clock,
    ILogger<CustomerPaymentService> logger)
{
    private readonly StripeCommerceOptions settings = options.Value;

    public bool Enabled => settings.Enabled;

    // ------------------------------------------------------------------ The business's Stripe account

    public Task<ConnectedAccount?> GetAccountAsync(int tenantId, CancellationToken cancellationToken = default) =>
        repository.GetConnectedAccountAsync(tenantId, cancellationToken);

    /// <summary>Whether the business can take payments online now: Stripe on, account ready, card payments active.</summary>
    public async Task<bool> CanAcceptPaymentsAsync(int tenantId, CancellationToken cancellationToken = default) =>
        settings.Enabled && (await repository.GetConnectedAccountAsync(tenantId, cancellationToken).ConfigureAwait(false))?.CanAcceptPayments == true;

    /// <summary>Creates the business's Stripe account if needed and returns Stripe's onboarding page for it.</summary>
    public async Task<Uri> StartOnboardingAsync(
        int tenantId, long actorUserId, string? email, string? country, Uri refreshUrl, Uri returnUrl, CancellationToken cancellationToken = default)
    {
        EnsureEnabled();
        var account = await repository.GetConnectedAccountAsync(tenantId, cancellationToken).ConfigureAwait(false);
        var accountId = account?.StripeAccountId;
        if (accountId is null)
        {
            var created = await accounts.CreateAccountAsync(tenantId, country ?? settings.DefaultCountry, email, $"kb-account-{tenantId}", cancellationToken)
                .ConfigureAwait(false);
            accountId = await repository.SaveConnectedAccountAsync(tenantId, created, actorUserId, cancellationToken).ConfigureAwait(false);
        }

        return await accounts.CreateOnboardingLinkAsync(accountId, refreshUrl, returnUrl, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Fetches the account from Stripe and stores what it can do (the owner's return from onboarding, account.updated).</summary>
    public async Task<ConnectedAccount?> RefreshAccountAsync(int tenantId, CancellationToken cancellationToken = default)
    {
        var account = await repository.GetConnectedAccountAsync(tenantId, cancellationToken).ConfigureAwait(false);
        if (account is null || !settings.Enabled)
        {
            return account;
        }

        await SyncAccountAsync(account.StripeAccountId, cancellationToken).ConfigureAwait(false);
        return await repository.GetConnectedAccountAsync(tenantId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<int?> SyncAccountAsync(string stripeAccountId, CancellationToken cancellationToken = default)
    {
        var snapshot = await accounts.GetAccountAsync(stripeAccountId, cancellationToken).ConfigureAwait(false);
        return await repository.UpdateConnectedAccountAsync(snapshot, cancellationToken).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------ Paying for a held appointment

    /// <summary>
    /// Opens a Stripe Checkout session for an appointment held as a reservation (spec §24 steps 2–4). The amount was
    /// calculated on the server. The URLs need the payment's id, so <paramref name="urls"/> builds them from it.
    /// </summary>
    public async Task<(long PaymentCheckoutId, Uri Url)> StartCheckoutAsync(
        int tenantId, long appointmentId, long customerId, string kind, decimal amount, string currencyCode, string description, string? customerEmail,
        Func<long, (Uri Success, Uri Cancel)> urls, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(urls);
        EnsureEnabled();
        var account = await repository.GetConnectedAccountAsync(tenantId, cancellationToken).ConfigureAwait(false);
        if (account is not { CanAcceptPayments: true })
        {
            throw new DomainValidationException("PublicBooking.PaymentUnavailable");
        }

        var fee = Math.Round(amount * settings.ApplicationFeeBasisPoints / 10_000m, 2, MidpointRounding.AwayFromZero);
        var expires = clock.GetUtcNow().UtcDateTime.AddMinutes(Math.Max(30, settings.CheckoutMinutes) + 1);
        var (checkoutId, _) = await repository.CreateCheckoutAsync(
            new NewPaymentCheckout(tenantId, appointmentId, customerId, kind, amount, currencyCode, fee, account.StripeAccountId, expires), cancellationToken)
            .ConfigureAwait(false);
        var (success, cancel) = urls(checkoutId);
        var session = await payments.CreateCheckoutAsync(new CustomerCheckoutRequest(
            account.StripeAccountId, tenantId, checkoutId, appointmentId, amount, currencyCode, fee, description, customerEmail, expires, success, cancel,
            $"kb-checkout-{tenantId}-{checkoutId}"), cancellationToken).ConfigureAwait(false);
        await repository.SetCheckoutSessionAsync(tenantId, checkoutId, session.Id, cancellationToken).ConfigureAwait(false);
        return (checkoutId, session.Url);
    }

    public Task<PaymentCheckout?> GetCheckoutAsync(int tenantId, long paymentCheckoutId, CancellationToken cancellationToken = default) =>
        repository.GetCheckoutAsync(tenantId, paymentCheckoutId, cancellationToken);

    /// <summary>
    /// The customer came back from Stripe without paying: the hold is let go at once and the session closed, so the
    /// time is free again. A payment that went through meanwhile is left for the webhook.
    /// </summary>
    public async Task CancelCheckoutAsync(int tenantId, long paymentCheckoutId, CancellationToken cancellationToken = default)
    {
        var checkout = await repository.GetCheckoutAsync(tenantId, paymentCheckoutId, cancellationToken).ConfigureAwait(false);
        if (checkout is not { StatusCode: CheckoutStatus.Pending })
        {
            return;
        }

        if (checkout.StripeCheckoutSessionId is { } session)
        {
            var current = await payments.GetCheckoutSessionAsync(checkout.StripeAccountId, session, cancellationToken).ConfigureAwait(false);
            if (current.Status == "complete")
            {
                return;
            }

            await payments.ExpireCheckoutSessionAsync(checkout.StripeAccountId, session, cancellationToken).ConfigureAwait(false);
        }

        if (await repository.SetCheckoutStatusAsync(tenantId, paymentCheckoutId, CheckoutStatus.Cancelled, CheckoutStatus.Pending, cancellationToken).ConfigureAwait(false)
            && checkout.AppointmentStatusCode == AppointmentStatusCatalogue.Reserved)
        {
            await engine.ReleaseReservationAsync(tenantId, checkout.AppointmentId, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Applies a Checkout session's state just fetched from Stripe (webhook processing, spec §24 steps 5–7). Paid: the
    /// payment is recorded once and the reservation confirmed. If the hold had already ended, or the appointment can
    /// no longer be confirmed, the money is refunded in full rather than kept for a booking that does not exist.
    /// Expired or failed: the hold is released.
    /// </summary>
    public async Task<bool> ApplyCheckoutAsync(string stripeAccountId, string sessionId, CancellationToken cancellationToken = default)
    {
        var checkout = await repository.GetCheckoutBySessionAsync(sessionId, cancellationToken).ConfigureAwait(false);
        if (checkout is null || checkout.StripeAccountId != stripeAccountId)
        {
            return false;
        }

        var session = await payments.GetCheckoutSessionAsync(stripeAccountId, sessionId, cancellationToken).ConfigureAwait(false);
        if (session.PaymentStatus == "paid" && session.PaymentIntentId is { } intent)
        {
            var recorded = await repository.RecordPaymentAsync(checkout.TenantId, checkout.PaymentCheckoutId, intent, clock.GetUtcNow().UtcDateTime, cancellationToken)
                .ConfigureAwait(false);
            if (recorded.PreviousStatusCode == CheckoutStatus.Refunded)
            {
                return true;
            }

            var current = await repository.GetCheckoutAsync(checkout.TenantId, checkout.PaymentCheckoutId, cancellationToken).ConfigureAwait(false);
            if (current!.AppointmentStatusCode == AppointmentStatusCatalogue.Reserved)
            {
                try
                {
                    await engine.ConfirmReservationAsync(checkout.TenantId, checkout.AppointmentId, cancellationToken).ConfigureAwait(false);
                    return true;
                }
                catch (BookerException exception)
                {
                    LogConfirmRefused(logger, checkout.TenantId, checkout.PaymentCheckoutId, exception.ReasonCode);
                    await engine.ReleaseReservationAsync(checkout.TenantId, checkout.AppointmentId, cancellationToken).ConfigureAwait(false);
                }
            }
            else if (recorded.PreviousStatusCode == CheckoutStatus.Paid)
            {
                // Already applied: the appointment was confirmed, then changed by the business. Nothing to do.
                return true;
            }

            await RefundLatePaymentAsync(current, recorded.AppointmentPaymentId, cancellationToken).ConfigureAwait(false);
            return true;
        }

        if (session.Status == "expired" || (session.Status == "complete" && session.PaymentStatus == "unpaid"))
        {
            var status = session.Status == "expired" ? CheckoutStatus.Expired : CheckoutStatus.Failed;
            if (await repository.SetCheckoutStatusAsync(checkout.TenantId, checkout.PaymentCheckoutId, status, CheckoutStatus.Pending, cancellationToken).ConfigureAwait(false)
                && checkout.AppointmentStatusCode == AppointmentStatusCatalogue.Reserved)
            {
                await engine.ReleaseReservationAsync(checkout.TenantId, checkout.AppointmentId, cancellationToken).ConfigureAwait(false);
            }
        }

        return true;
    }

    /// <summary>
    /// Closes the Stripe session of every open payment whose hold has ended, so no one pays for a time that is no
    /// longer held (the business's hold is usually shorter than Stripe's 30-minute minimum). Releases holds whose
    /// session has expired.
    /// </summary>
    public async Task<int> CloseStaleCheckoutsAsync(CancellationToken cancellationToken = default)
    {
        if (!settings.Enabled)
        {
            return 0;
        }

        var closed = 0;
        foreach (var stale in await repository.ListStaleCheckoutsAsync(50, cancellationToken).ConfigureAwait(false))
        {
            try
            {
                if (stale.StripeCheckoutSessionId is { } session)
                {
                    var current = await payments.GetCheckoutSessionAsync(stale.StripeAccountId, session, cancellationToken).ConfigureAwait(false);
                    if (current.Status == "complete")
                    {
                        await ApplyCheckoutAsync(stale.StripeAccountId, session, cancellationToken).ConfigureAwait(false);
                        continue;
                    }

                    if (current.Status == "open")
                    {
                        await payments.ExpireCheckoutSessionAsync(stale.StripeAccountId, session, cancellationToken).ConfigureAwait(false);
                    }
                }

                if (await repository.SetCheckoutStatusAsync(stale.TenantId, stale.PaymentCheckoutId, CheckoutStatus.Expired, CheckoutStatus.Pending, cancellationToken)
                        .ConfigureAwait(false))
                {
                    closed++;
                    if (stale.AppointmentStatusCode == AppointmentStatusCatalogue.Reserved)
                    {
                        await engine.ReleaseReservationAsync(stale.TenantId, stale.AppointmentId, cancellationToken).ConfigureAwait(false);
                    }
                }
            }
            catch (Exception exception) when (exception is StripeGatewayException or BookerException)
            {
                LogCloseFailed(logger, exception, stale.TenantId, stale.PaymentCheckoutId);
            }
        }

        return closed;
    }

    // ------------------------------------------------------------------ Payments and refunds

    public Task<IReadOnlyList<AppointmentPayment>> ListPaymentsAsync(int tenantId, CancellationToken cancellationToken = default) =>
        repository.ListPaymentsAsync(tenantId, 50, cancellationToken);

    public Task<AppointmentPayment?> GetPaymentAsync(int tenantId, long appointmentPaymentId, CancellationToken cancellationToken = default) =>
        repository.GetPaymentAsync(tenantId, appointmentPaymentId, cancellationToken);

    public Task<IReadOnlyList<PaymentRefund>> ListRefundsAsync(int tenantId, long appointmentPaymentId, CancellationToken cancellationToken = default) =>
        repository.ListRefundsAsync(tenantId, appointmentPaymentId, cancellationToken);

    /// <summary>
    /// Refunds all or part of a payment on the business's account. The refund is recorded before Stripe is asked, so
    /// two requests at once can never give back more than was paid; Stripe's answer, and later its webhook, settle it.
    /// </summary>
    public async Task<PaymentRefund> RefundAsync(
        int tenantId, long? actorUserId, long appointmentPaymentId, decimal amount, string? reason, CancellationToken cancellationToken = default)
    {
        EnsureEnabled();
        var payment = await repository.GetPaymentAsync(tenantId, appointmentPaymentId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException();
        amount = Math.Round(amount, 2, MidpointRounding.AwayFromZero);
        var refundId = await repository.CreateRefundAsync(tenantId, appointmentPaymentId, amount, reason, actorUserId, cancellationToken).ConfigureAwait(false);
        try
        {
            var refund = await payments.CreateRefundAsync(
                payment.StripeAccountId, payment.StripePaymentIntentId, amount, payment.CurrencyCode, $"kb-refund-{tenantId}-{refundId}", cancellationToken)
                .ConfigureAwait(false);
            await repository.SetRefundAsync(tenantId, refundId, refund.Id, RefundStatus.FromStripe(refund.Status), cancellationToken).ConfigureAwait(false);
        }
        catch (StripeGatewayException exception)
        {
            await repository.SetRefundAsync(tenantId, refundId, null, "Failed", CancellationToken.None).ConfigureAwait(false);
            throw new DomainValidationException("Payment.RefundFailed", exception);
        }

        return (await repository.ListRefundsAsync(tenantId, appointmentPaymentId, cancellationToken).ConfigureAwait(false)).First(r => r.PaymentRefundId == refundId);
    }

    /// <summary>Applies a refund's state just fetched from Stripe, including refunds made in the Stripe dashboard.</summary>
    public async Task<bool> ApplyRefundAsync(string stripeAccountId, string refundId, CancellationToken cancellationToken = default)
    {
        var refund = await payments.GetRefundAsync(stripeAccountId, refundId, cancellationToken).ConfigureAwait(false);
        return await repository.ApplyRefundAsync(stripeAccountId, refund, cancellationToken).ConfigureAwait(false) is not null;
    }

    private async Task RefundLatePaymentAsync(PaymentCheckout checkout, long appointmentPaymentId, CancellationToken cancellationToken)
    {
        var refunds = await repository.ListRefundsAsync(checkout.TenantId, appointmentPaymentId, cancellationToken).ConfigureAwait(false);
        if (refunds.Count == 0)
        {
            await RefundAsync(checkout.TenantId, null, appointmentPaymentId, checkout.Amount, "Payment.LateRefund", cancellationToken).ConfigureAwait(false);
        }

        await repository.SetCheckoutStatusAsync(checkout.TenantId, checkout.PaymentCheckoutId, CheckoutStatus.Refunded, CheckoutStatus.Paid, cancellationToken)
            .ConfigureAwait(false);
        LogLateRefund(logger, checkout.TenantId, checkout.PaymentCheckoutId);
    }

    private void EnsureEnabled()
    {
        if (!settings.Enabled)
        {
            throw new DomainValidationException("PublicBooking.PaymentUnavailable");
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Payment {CheckoutId} of business {TenantId} could not confirm its appointment ({Reason}); refunding.")]
    private static partial void LogConfirmRefused(ILogger logger, int tenantId, long checkoutId, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Payment {CheckoutId} of business {TenantId} arrived after its hold ended and was refunded.")]
    private static partial void LogLateRefund(ILogger logger, int tenantId, long checkoutId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not close payment {CheckoutId} of business {TenantId}; the next run tries again.")]
    private static partial void LogCloseFailed(ILogger logger, Exception exception, int tenantId, long checkoutId);
}
