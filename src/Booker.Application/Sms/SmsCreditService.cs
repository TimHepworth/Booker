using Booker.Application.Payments;
using Booker.Domain.Exceptions;
using Microsoft.Extensions.Options;

namespace Booker.Application.Sms;

/// <summary>
/// Buying SMS credits (spec §25): packages and prices come from the database, never the code; the purchase goes
/// through Stripe Checkout on the platform account with the package's own Stripe price. Credits are added only when a
/// verified webhook is processed and the session fetched from Stripe is paid in full, never on the browser's return.
/// </summary>
public sealed class SmsCreditService(
    ISmsWalletRepository repository,
    BillingService billing,
    ICreditPurchaseGateway gateway,
    IOptions<StripeCommerceOptions> options)
{
    public bool Enabled => options.Value.Enabled;

    /// <summary>The packages on sale in the currency, smallest first, with the price per credit and the saving.</summary>
    public async Task<IReadOnlyList<SmsCreditOffer>> ListOffersAsync(string currencyCode, CancellationToken cancellationToken = default)
    {
        var packages = await repository.ListPackagesAsync(currencyCode, cancellationToken).ConfigureAwait(false);
        return Offers(packages);
    }

    /// <summary>
    /// Quantity discounts as shown to the business: each package's price per credit, and how much less that is than
    /// the dearest per-credit price on offer (normally the smallest package), rounded down to a whole percent.
    /// </summary>
    public static IReadOnlyList<SmsCreditOffer> Offers(IReadOnlyList<SmsCreditPackage> packages)
    {
        ArgumentNullException.ThrowIfNull(packages);
        var valid = packages.Where(p => p.Credits > 0 && p.Amount > 0).ToList();
        if (valid.Count == 0)
        {
            return [];
        }

        var baseline = valid.Max(p => p.Amount / p.Credits);
        return valid.Select(p =>
        {
            var perCredit = p.Amount / p.Credits;
            var saving = (int)Math.Floor((1m - (perCredit / baseline)) * 100m);
            return new SmsCreditOffer(
                p.Code, p.Credits, p.Amount, p.CurrencyCode, p.IsRecommended, p.CanBuy, Math.Round(perCredit, 4, MidpointRounding.AwayFromZero),
                Math.Max(0, saving));
        }).ToList();
    }

    public Task<IReadOnlyList<SmsCreditPurchase>> ListPurchasesAsync(int tenantId, CancellationToken cancellationToken = default) =>
        repository.ListPurchasesAsync(tenantId, 50, cancellationToken);

    public Task<SmsCreditPurchase?> GetPurchaseAsync(int tenantId, long purchaseId, CancellationToken cancellationToken = default) =>
        repository.GetPurchaseAsync(tenantId, purchaseId, cancellationToken);

    /// <summary>
    /// Records a pending purchase and opens Stripe Checkout for it. <paramref name="successUrl"/> receives the purchase
    /// id through <paramref name="successUrlFor"/>, so the return page can wait for that purchase's webhook.
    /// </summary>
    public async Task<Uri> StartPurchaseAsync(
        int tenantId, string businessName, string? email, long? actorUserId, string packageCode, string currencyCode, Func<long, Uri> successUrlFor,
        Uri cancelUrl, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(successUrlFor);
        if (!Enabled)
        {
            throw new DomainValidationException("Billing.Unavailable");
        }

        var purchase = await repository.CreatePurchaseAsync(tenantId, packageCode, currencyCode, actorUserId, false, cancellationToken).ConfigureAwait(false);
        if (purchase.StripePriceId is not { } priceId)
        {
            throw new DomainValidationException("Sms.PackageUnavailable");
        }

        var customerId = await billing.EnsureCustomerAsync(tenantId, businessName, email, cancellationToken).ConfigureAwait(false);
        var session = await gateway.CreateCreditCheckoutAsync(
            new CreditCheckoutRequest(tenantId, purchase.Id, customerId, priceId, successUrlFor(purchase.Id), cancelUrl, $"kb-sms-{tenantId}-{purchase.Id}"),
            cancellationToken).ConfigureAwait(false);
        await repository.SetPurchaseSessionAsync(tenantId, purchase.Id, session.Id, cancellationToken).ConfigureAwait(false);
        return session.Url;
    }

    /// <summary>
    /// Applies a platform Checkout session in payment mode, as fetched from Stripe. Returns false when the session is
    /// not a KeyBooker SMS purchase. A paid session adds its credits once; an expired or failed one closes the purchase.
    /// </summary>
    public async Task<bool> ApplyCheckoutAsync(StripeCheckoutSnapshot session, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session.Mode != "payment")
        {
            return false;
        }

        if (session.Status == "expired")
        {
            await repository.ExpirePurchaseAsync(session.Id, cancellationToken).ConfigureAwait(false);
            return true;
        }

        if (session.Status != "complete" || session.PaymentStatus != "paid")
        {
            // Still open, or an asynchronous payment still processing: a later event finishes it.
            return true;
        }

        try
        {
            await repository.CompletePurchaseAsync(session.Id, session.PaymentIntentId, session.AmountTotal, session.CurrencyCode, cancellationToken)
                .ConfigureAwait(false);
            return true;
        }
        catch (NotFoundException)
        {
            return false;
        }
    }

    /// <summary>An asynchronous payment failed after Checkout completed: the purchase is closed without credits.</summary>
    public Task<bool> FailCheckoutAsync(string sessionId, CancellationToken cancellationToken = default) =>
        repository.ExpirePurchaseAsync(sessionId, cancellationToken);

    /// <summary>
    /// A refund on a platform charge, as fetched from Stripe. If it paid for SMS credits, the refunded share of them
    /// is removed (as far as the balance allows). Returns false when the charge is not an SMS purchase.
    /// </summary>
    public async Task<bool> ApplyChargeRefundAsync(string chargeId, CancellationToken cancellationToken = default)
    {
        var charge = await gateway.GetChargeAsync(chargeId, cancellationToken).ConfigureAwait(false);
        if (charge.PaymentIntentId is not { } paymentIntentId || charge.AmountRefunded <= 0)
        {
            return false;
        }

        var refund = await repository.ApplyRefundAsync(paymentIntentId, charge.AmountRefunded, cancellationToken).ConfigureAwait(false);
        return refund is not null;
    }
}
