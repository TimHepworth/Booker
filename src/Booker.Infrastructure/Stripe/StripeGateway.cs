using System.Globalization;
using Booker.Application.Payments;
using Microsoft.Extensions.Options;
using Stripe;
using Stripe.Checkout;

namespace Booker.Infrastructure.Stripe;

/// <summary>Stripe keys and secrets from environment configuration (ARCHITECTURE §10.3); never in source control.</summary>
public sealed class StripeKeys
{
    public string? SecretKey { get; set; }

    public string? PlatformWebhookSecret { get; set; }

    public string? ConnectWebhookSecret { get; set; }

    /// <summary>Webhook timestamps older than this are refused (replay protection).</summary>
    public int WebhookToleranceSeconds { get; set; } = 300;
}

/// <summary>
/// The Stripe ports, implemented with Stripe.net and its pinned API version (ADR-016). Customer payments are direct
/// charges on the business's connected account (the Stripe-Account header); the platform's own calls (subscriptions)
/// have none. Every create call sends an idempotency key, so a retried request never charges or creates twice.
/// </summary>
public sealed class StripeGateway(IOptions<StripeKeys> keys) : IStripeBillingGateway, IConnectedAccountGateway, ICustomerPaymentGateway, ICreditPurchaseGateway
{
    private readonly Lazy<StripeClient> client = new(() => new StripeClient(
        keys.Value.SecretKey ?? throw new InvalidOperationException("Stripe:SecretKey is not configured.")));

    // ------------------------------------------------------------------ Platform: subscriptions

    public Task<string> CreateCustomerAsync(int tenantId, string businessName, string? email, string idempotencyKey, CancellationToken cancellationToken = default) =>
        CallAsync(async () => (await new CustomerService(client.Value).CreateAsync(new CustomerCreateOptions
        {
            Name = businessName,
            Email = email,
            Metadata = new Dictionary<string, string> { ["kb_tenant_id"] = tenantId.ToString(CultureInfo.InvariantCulture) },
        }, new RequestOptions { IdempotencyKey = idempotencyKey }, cancellationToken).ConfigureAwait(false)).Id);

    public Task<StripeRedirect> CreateSubscriptionCheckoutAsync(SubscriptionCheckoutRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenant = request.TenantId.ToString(CultureInfo.InvariantCulture);
        return CallAsync(async () =>
        {
            var session = await new SessionService(client.Value).CreateAsync(new SessionCreateOptions
            {
                Mode = "subscription",
                Customer = request.CustomerId,
                ClientReferenceId = tenant,
                LineItems = [new SessionLineItemOptions { Price = request.PriceId, Quantity = 1 }],
                SuccessUrl = request.SuccessUrl.ToString(),
                CancelUrl = request.CancelUrl.ToString(),
                SubscriptionData = new SessionSubscriptionDataOptions { Metadata = new Dictionary<string, string> { ["kb_tenant_id"] = tenant } },
            }, new RequestOptions { IdempotencyKey = request.IdempotencyKey }, cancellationToken).ConfigureAwait(false);
            return new StripeRedirect(session.Id, new Uri(session.Url));
        });
    }

    public Task<Uri> CreatePortalSessionAsync(string customerId, Uri returnUrl, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(returnUrl);
        return CallAsync(async () => new Uri((await new global::Stripe.BillingPortal.SessionService(client.Value).CreateAsync(
            new global::Stripe.BillingPortal.SessionCreateOptions { Customer = customerId, ReturnUrl = returnUrl.ToString() },
            cancellationToken: cancellationToken).ConfigureAwait(false)).Url));
    }

    Task<StripeCheckoutSnapshot> IStripeBillingGateway.GetCheckoutSessionAsync(string sessionId, CancellationToken cancellationToken) =>
        CallAsync(async () => Snapshot(await new SessionService(client.Value).GetAsync(sessionId, cancellationToken: cancellationToken).ConfigureAwait(false)));

    public Task<StripeSubscriptionSnapshot> GetSubscriptionAsync(string subscriptionId, CancellationToken cancellationToken = default) =>
        CallAsync(async () =>
        {
            var subscription = await new SubscriptionService(client.Value).GetAsync(subscriptionId, cancellationToken: cancellationToken).ConfigureAwait(false);
            var item = subscription.Items.Data.FirstOrDefault() ?? throw new StripeGatewayException("The subscription has no price.");
            return new StripeSubscriptionSnapshot(
                subscription.Id, subscription.CustomerId, subscription.Status, item.Price.Id, Utc(item.CurrentPeriodStart), Utc(item.CurrentPeriodEnd),
                subscription.CancelAtPeriodEnd);
        });

    public Task<StripeInvoiceSnapshot> GetInvoiceAsync(string invoiceId, CancellationToken cancellationToken = default) =>
        CallAsync(async () =>
        {
            var invoice = await new InvoiceService(client.Value).GetAsync(invoiceId, cancellationToken: cancellationToken).ConfigureAwait(false);
            var currency = invoice.Currency.ToUpperInvariant();
            return new StripeInvoiceSnapshot(
                invoice.Id, invoice.CustomerId, invoice.Number, invoice.Status, StripeMoney.FromMinor(invoice.AmountDue, currency),
                StripeMoney.FromMinor(invoice.AmountPaid, currency), currency, invoice.HostedInvoiceUrl, invoice.InvoicePdf, Utc(invoice.PeriodStart),
                Utc(invoice.PeriodEnd), Utc(invoice.Created) ?? DateTime.UtcNow);
        });

    // ------------------------------------------------------------------ Platform: SMS credits

    public Task<StripeRedirect> CreateCreditCheckoutAsync(CreditCheckoutRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var metadata = new Dictionary<string, string>
        {
            ["kb_tenant_id"] = request.TenantId.ToString(CultureInfo.InvariantCulture),
            ["kb_sms_purchase_id"] = request.PurchaseId.ToString(CultureInfo.InvariantCulture),
        };
        return CallAsync(async () =>
        {
            var session = await new SessionService(client.Value).CreateAsync(new SessionCreateOptions
            {
                Mode = "payment",
                Customer = request.CustomerId,
                ClientReferenceId = request.PurchaseId.ToString(CultureInfo.InvariantCulture),
                LineItems = [new SessionLineItemOptions { Price = request.PriceId, Quantity = 1 }],
                PaymentIntentData = new SessionPaymentIntentDataOptions { Metadata = metadata },
                Metadata = metadata,
                SuccessUrl = request.SuccessUrl.ToString(),
                CancelUrl = request.CancelUrl.ToString(),
            }, new RequestOptions { IdempotencyKey = request.IdempotencyKey }, cancellationToken).ConfigureAwait(false);
            return new StripeRedirect(session.Id, new Uri(session.Url));
        });
    }

    public Task<StripeChargeSnapshot> GetChargeAsync(string chargeId, CancellationToken cancellationToken = default) =>
        CallAsync(async () =>
        {
            var charge = await new ChargeService(client.Value).GetAsync(chargeId, cancellationToken: cancellationToken).ConfigureAwait(false);
            var currency = charge.Currency.ToUpperInvariant();
            return new StripeChargeSnapshot(
                charge.Id, charge.PaymentIntentId, StripeMoney.FromMinor(charge.Amount, currency), StripeMoney.FromMinor(charge.AmountRefunded, currency), currency);
        });

    public Task<StripeRedirect> CreateSetupCheckoutAsync(
        int tenantId, string customerId, string currencyCode, Uri successUrl, Uri cancelUrl, string idempotencyKey, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(successUrl);
        ArgumentNullException.ThrowIfNull(cancelUrl);
        var tenant = tenantId.ToString(CultureInfo.InvariantCulture);
        return CallAsync(async () =>
        {
            // Setup mode saves a card for later off-session use (automatic SMS top-up, spec §29); nothing is charged.
            var session = await new SessionService(client.Value).CreateAsync(new SessionCreateOptions
            {
                Mode = "setup",
                Customer = customerId,
                Currency = currencyCode.ToLowerInvariant(),
                ClientReferenceId = tenant,
                SetupIntentData = new SessionSetupIntentDataOptions { Metadata = new Dictionary<string, string> { ["kb_tenant_id"] = tenant, ["kb_purpose"] = "sms_auto_topup" } },
                Metadata = new Dictionary<string, string> { ["kb_tenant_id"] = tenant, ["kb_purpose"] = "sms_auto_topup" },
                SuccessUrl = successUrl.ToString(),
                CancelUrl = cancelUrl.ToString(),
            }, new RequestOptions { IdempotencyKey = idempotencyKey }, cancellationToken).ConfigureAwait(false);
            return new StripeRedirect(session.Id, new Uri(session.Url));
        });
    }

    public Task<StripeSetupResult> GetSetupResultAsync(string sessionId, CancellationToken cancellationToken = default) =>
        CallAsync(async () =>
        {
            var session = await new SessionService(client.Value).GetAsync(
                sessionId, new SessionGetOptions { Expand = ["setup_intent"] }, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (session.Mode != "setup" || session.Status != "complete" || session.SetupIntent is not { Status: "succeeded" } intent)
            {
                return new StripeSetupResult(session.CustomerId, null);
            }

            return new StripeSetupResult(session.CustomerId ?? intent.CustomerId, intent.PaymentMethodId);
        });

    public async Task<StripePaymentIntentSnapshot> CreateOffSessionPaymentAsync(OffSessionPaymentRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var metadata = new Dictionary<string, string>
        {
            ["kb_tenant_id"] = request.TenantId.ToString(CultureInfo.InvariantCulture),
            ["kb_sms_purchase_id"] = request.PurchaseId.ToString(CultureInfo.InvariantCulture),
            ["kb_purpose"] = "sms_auto_topup",
        };
        try
        {
            var intent = await new PaymentIntentService(client.Value).CreateAsync(new PaymentIntentCreateOptions
            {
                Amount = StripeMoney.ToMinor(request.Amount, request.CurrencyCode),
                Currency = request.CurrencyCode.ToLowerInvariant(),
                Customer = request.CustomerId,
                PaymentMethod = request.PaymentMethodId,
                OffSession = true,
                Confirm = true,
                Description = "KeyBooker SMS credits (automatic top-up)",
                Metadata = metadata,
            }, new RequestOptions { IdempotencyKey = request.IdempotencyKey }, cancellationToken).ConfigureAwait(false);
            return Snapshot(intent);
        }
        catch (StripeException exception) when (exception.StripeError?.PaymentIntent is { } failed)
        {
            // A declined card, or one that needs the cardholder to authenticate, is an outcome rather than an error.
            return Snapshot(failed) with { ErrorCode = exception.StripeError.DeclineCode ?? exception.StripeError.Code };
        }
        catch (StripeException exception)
        {
            throw new StripeGatewayException($"Stripe refused the request ({exception.StripeError?.Type ?? "error"}: {exception.StripeError?.Code ?? exception.HttpStatusCode.ToString()}).", exception);
        }
        catch (HttpRequestException exception)
        {
            throw new StripeGatewayException("Stripe could not be reached.", exception);
        }
    }

    public Task<StripePaymentIntentSnapshot> GetPaymentIntentAsync(string paymentIntentId, CancellationToken cancellationToken = default) =>
        CallAsync(async () => Snapshot(await new PaymentIntentService(client.Value).GetAsync(paymentIntentId, cancellationToken: cancellationToken).ConfigureAwait(false)));

    private static StripePaymentIntentSnapshot Snapshot(PaymentIntent intent)
    {
        var currency = intent.Currency.ToUpperInvariant();
        return new StripePaymentIntentSnapshot(
            intent.Id, intent.Status, StripeMoney.FromMinor(intent.Amount, currency), StripeMoney.FromMinor(intent.AmountReceived, currency), currency,
            intent.LastPaymentError?.DeclineCode ?? intent.LastPaymentError?.Code);
    }

    // ------------------------------------------------------------------ Connect: the business's account

    public Task<string> CreateAccountAsync(int tenantId, string country, string? email, string idempotencyKey, CancellationToken cancellationToken = default) =>
        CallAsync(async () => (await new AccountService(client.Value).CreateAsync(new AccountCreateOptions
        {
            // A Standard account: the business owns its Stripe dashboard and is the merchant of record (ADR-017).
            Type = "standard",
            Country = country,
            Email = email,
            Metadata = new Dictionary<string, string> { ["kb_tenant_id"] = tenantId.ToString(CultureInfo.InvariantCulture) },
        }, new RequestOptions { IdempotencyKey = idempotencyKey }, cancellationToken).ConfigureAwait(false)).Id);

    public Task<Uri> CreateOnboardingLinkAsync(string accountId, Uri refreshUrl, Uri returnUrl, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(refreshUrl);
        ArgumentNullException.ThrowIfNull(returnUrl);
        return CallAsync(async () => new Uri((await new AccountLinkService(client.Value).CreateAsync(new AccountLinkCreateOptions
        {
            Account = accountId,
            Type = "account_onboarding",
            RefreshUrl = refreshUrl.ToString(),
            ReturnUrl = returnUrl.ToString(),
        }, cancellationToken: cancellationToken).ConfigureAwait(false)).Url));
    }

    public Task<ConnectedAccountSnapshot> GetAccountAsync(string accountId, CancellationToken cancellationToken = default) =>
        CallAsync(async () =>
        {
            var account = await new AccountService(client.Value).GetAsync(accountId, cancellationToken: cancellationToken).ConfigureAwait(false);
            return new ConnectedAccountSnapshot(
                account.Id, account.ChargesEnabled, account.PayoutsEnabled, account.DetailsSubmitted, account.Capabilities?.CardPayments,
                account.DefaultCurrency?.ToUpperInvariant(), account.Country?.ToUpperInvariant());
        });

    // ------------------------------------------------------------------ Connect: customers' payments

    public Task<StripeRedirect> CreateCheckoutAsync(CustomerCheckoutRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var metadata = new Dictionary<string, string>
        {
            ["kb_tenant_id"] = request.TenantId.ToString(CultureInfo.InvariantCulture),
            ["kb_payment_id"] = request.PaymentCheckoutId.ToString(CultureInfo.InvariantCulture),
            ["kb_appointment_id"] = request.AppointmentId.ToString(CultureInfo.InvariantCulture),
        };
        return CallAsync(async () =>
        {
            var session = await new SessionService(client.Value).CreateAsync(new SessionCreateOptions
            {
                Mode = "payment",
                CustomerEmail = request.CustomerEmail,
                ExpiresAt = request.ExpiresUtc,
                ClientReferenceId = request.PaymentCheckoutId.ToString(CultureInfo.InvariantCulture),
                LineItems =
                [
                    new SessionLineItemOptions
                    {
                        Quantity = 1,
                        PriceData = new SessionLineItemPriceDataOptions
                        {
                            Currency = request.CurrencyCode.ToLowerInvariant(),
                            UnitAmount = StripeMoney.ToMinor(request.Amount, request.CurrencyCode),
                            ProductData = new SessionLineItemPriceDataProductDataOptions { Name = request.Description },
                        },
                    },
                ],
                PaymentIntentData = new SessionPaymentIntentDataOptions
                {
                    ApplicationFeeAmount = request.ApplicationFeeAmount > 0 ? StripeMoney.ToMinor(request.ApplicationFeeAmount, request.CurrencyCode) : null,
                    Metadata = metadata,
                },
                Metadata = metadata,
                SuccessUrl = request.SuccessUrl.ToString(),
                CancelUrl = request.CancelUrl.ToString(),
            }, new RequestOptions { StripeAccount = request.AccountId, IdempotencyKey = request.IdempotencyKey }, cancellationToken).ConfigureAwait(false);
            return new StripeRedirect(session.Id, new Uri(session.Url));
        });
    }

    public Task<StripeCheckoutSnapshot> GetCheckoutSessionAsync(string accountId, string sessionId, CancellationToken cancellationToken = default) =>
        CallAsync(async () => Snapshot(await new SessionService(client.Value).GetAsync(
            sessionId, requestOptions: new RequestOptions { StripeAccount = accountId }, cancellationToken: cancellationToken).ConfigureAwait(false)));

    public Task ExpireCheckoutSessionAsync(string accountId, string sessionId, CancellationToken cancellationToken = default) =>
        CallAsync(async () => (await new SessionService(client.Value).ExpireAsync(
            sessionId, requestOptions: new RequestOptions { StripeAccount = accountId }, cancellationToken: cancellationToken).ConfigureAwait(false)).Id);

    public Task<StripeRefundSnapshot> CreateRefundAsync(
        string accountId, string paymentIntentId, decimal amount, string currencyCode, string idempotencyKey, CancellationToken cancellationToken = default) =>
        CallAsync(async () => Snapshot(await new RefundService(client.Value).CreateAsync(
            new RefundCreateOptions { PaymentIntent = paymentIntentId, Amount = StripeMoney.ToMinor(amount, currencyCode) },
            new RequestOptions { StripeAccount = accountId, IdempotencyKey = idempotencyKey }, cancellationToken).ConfigureAwait(false)));

    public Task<StripeRefundSnapshot> GetRefundAsync(string accountId, string refundId, CancellationToken cancellationToken = default) =>
        CallAsync(async () => Snapshot(await new RefundService(client.Value).GetAsync(
            refundId, requestOptions: new RequestOptions { StripeAccount = accountId }, cancellationToken: cancellationToken).ConfigureAwait(false)));

    private static StripeCheckoutSnapshot Snapshot(Session session)
    {
        var currency = session.Currency?.ToUpperInvariant();
        return new(
            session.Id, session.Mode, session.Status, session.PaymentStatus, session.PaymentIntentId, session.SubscriptionId, session.CustomerId,
            session.AmountTotal is { } total && currency is not null ? StripeMoney.FromMinor(total, currency) : null, currency);
    }

    private static StripeRefundSnapshot Snapshot(Refund refund)
    {
        var currency = refund.Currency.ToUpperInvariant();
        return new StripeRefundSnapshot(refund.Id, refund.PaymentIntentId, StripeMoney.FromMinor(refund.Amount, currency), currency, refund.Status);
    }

    private static DateTime? Utc(DateTime value) => value == default ? null : DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static async Task<T> CallAsync<T>(Func<Task<T>> call)
    {
        try
        {
            return await call().ConfigureAwait(false);
        }
        catch (StripeException exception)
        {
            // Stripe's error code and type only: its message can quote what was sent.
            throw new StripeGatewayException($"Stripe refused the request ({exception.StripeError?.Type ?? "error"}: {exception.StripeError?.Code ?? exception.HttpStatusCode.ToString()}).", exception);
        }
        catch (HttpRequestException exception)
        {
            throw new StripeGatewayException("Stripe could not be reached.", exception);
        }
    }
}

/// <summary>Amounts in Stripe's smallest currency unit.</summary>
public static class StripeMoney
{
    private static readonly HashSet<string> ZeroDecimal = new(StringComparer.OrdinalIgnoreCase)
    {
        "BIF", "CLP", "DJF", "GNF", "JPY", "KMF", "KRW", "MGA", "PYG", "RWF", "UGX", "VND", "VUV", "XAF", "XOF", "XPF",
    };

    public static long ToMinor(decimal amount, string currencyCode) =>
        (long)Math.Round(ZeroDecimal.Contains(currencyCode) ? amount : amount * 100m, 0, MidpointRounding.AwayFromZero);

    public static decimal FromMinor(long amount, string currencyCode) => ZeroDecimal.Contains(currencyCode) ? amount : amount / 100m;
}
