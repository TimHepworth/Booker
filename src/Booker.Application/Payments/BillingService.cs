using Booker.Domain.Exceptions;
using Microsoft.Extensions.Options;

namespace Booker.Application.Payments;

/// <summary>
/// The business's SaaS subscription through Stripe Billing (spec §23): Checkout to start a paid plan, the Customer
/// Portal to change plan, card or cancel, and the invoices. Nothing here changes the plan: that happens only when a
/// verified webhook is processed (<see cref="StripeWebhookProcessor"/>), never on the browser's return from Stripe.
/// </summary>
public sealed class BillingService(
    IPaymentRepository repository, IStripeBillingGateway gateway, IOptions<StripeCommerceOptions> options)
{
    private readonly StripeCommerceOptions settings = options.Value;

    public bool Enabled => settings.Enabled;

    public Task<BillingCustomer> GetCustomerAsync(int tenantId, CancellationToken cancellationToken = default) =>
        repository.GetBillingCustomerAsync(tenantId, cancellationToken);

    public Task<IReadOnlyList<BillingInvoice>> ListInvoicesAsync(int tenantId, CancellationToken cancellationToken = default) =>
        repository.ListInvoicesAsync(tenantId, 24, cancellationToken);

    /// <summary>
    /// Where to send the owner to pay for <paramref name="planCode"/>: a new Checkout session, or the Customer Portal
    /// when the business already has a live Stripe subscription (upgrades, downgrades and cancellation happen there).
    /// </summary>
    public async Task<Uri> StartAsync(
        int tenantId, string businessName, string? email, string planCode, string interval, string currencyCode, Uri successUrl, Uri cancelUrl, Uri portalReturnUrl,
        CancellationToken cancellationToken = default)
    {
        EnsureEnabled();
        var customer = await repository.GetBillingCustomerAsync(tenantId, cancellationToken).ConfigureAwait(false);
        if (customer is { StripeCustomerId: { } existing, LiveSubscriptionId: not null })
        {
            return await gateway.CreatePortalSessionAsync(existing, portalReturnUrl, cancellationToken).ConfigureAwait(false);
        }

        var priceId = await repository.GetCheckoutPriceAsync(planCode, currencyCode, interval, cancellationToken).ConfigureAwait(false)
            ?? throw new DomainValidationException("Billing.PlanUnavailable");
        var customerId = customer.StripeCustomerId ?? await CreateCustomerAsync(tenantId, businessName, email, cancellationToken).ConfigureAwait(false);

        // One Checkout per business, plan and minute: a double click does not open two sessions.
        var key = $"kb-sub-{tenantId}-{priceId}-{DateTime.UtcNow:yyyyMMddHHmm}";
        var session = await gateway.CreateSubscriptionCheckoutAsync(
            new SubscriptionCheckoutRequest(tenantId, customerId, priceId, successUrl, cancelUrl, key), cancellationToken).ConfigureAwait(false);
        return session.Url;
    }

    /// <summary>The Stripe Customer Portal, where the owner changes card, plan or cancels and finds every invoice.</summary>
    public async Task<Uri> PortalAsync(int tenantId, Uri returnUrl, CancellationToken cancellationToken = default)
    {
        EnsureEnabled();
        var customer = await repository.GetBillingCustomerAsync(tenantId, cancellationToken).ConfigureAwait(false);
        var customerId = customer.StripeCustomerId ?? throw new DomainValidationException("Billing.NoCustomer");
        return await gateway.CreatePortalSessionAsync(customerId, returnUrl, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The business's Stripe customer on the platform account, created once and shared by subscriptions and SMS credits.</summary>
    public async Task<string> EnsureCustomerAsync(int tenantId, string businessName, string? email, CancellationToken cancellationToken = default)
    {
        var customer = await repository.GetBillingCustomerAsync(tenantId, cancellationToken).ConfigureAwait(false);
        return customer.StripeCustomerId ?? await CreateCustomerAsync(tenantId, businessName, email, cancellationToken).ConfigureAwait(false);
    }

    private async Task<string> CreateCustomerAsync(int tenantId, string businessName, string? email, CancellationToken cancellationToken)
    {
        var created = await gateway.CreateCustomerAsync(tenantId, businessName, email, $"kb-customer-{tenantId}", cancellationToken).ConfigureAwait(false);
        return await repository.SaveBillingCustomerAsync(tenantId, created, cancellationToken).ConfigureAwait(false);
    }

    private void EnsureEnabled()
    {
        if (!settings.Enabled)
        {
            throw new DomainValidationException("Billing.Unavailable");
        }
    }
}
