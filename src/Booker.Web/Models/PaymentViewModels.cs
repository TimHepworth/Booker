using Booker.Application.Entitlements;
using Booker.Application.Payments;

namespace Booker.Web.Models;

/// <summary>The owner's subscription screen: the plan in force, plans to buy and the invoice history (spec §23).</summary>
public sealed class BillingPageViewModel
{
    public required EntitlementSet Entitlements { get; init; }

    public required IReadOnlyList<PricingPlan> Plans { get; init; }

    public required IReadOnlyList<BillingInvoice> Invoices { get; init; }

    public required string CurrencyCode { get; init; }

    /// <summary>Stripe is configured for this installation.</summary>
    public bool Enabled { get; init; }

    /// <summary>The business is a Stripe customer (has paid or started paying before).</summary>
    public bool HasCustomer { get; init; }

    /// <summary>A Stripe subscription is live: changes go through the Customer Portal.</summary>
    public bool HasLiveSubscription { get; init; }

    /// <summary>"success" after Checkout: the page waits for Stripe's webhook rather than trusting the redirect.</summary>
    public string? CheckoutResult { get; init; }

    public string StatusUrl { get; init; } = "/app/billing/status";

    /// <summary>Back from Checkout but Stripe's webhook has not arrived yet.</summary>
    public bool Waiting => CheckoutResult == "success" && !HasLiveSubscription;

    /// <summary>Paid plans with a price in the business's currency.</summary>
    public IEnumerable<PricingPlan> PaidPlans => Plans.Where(p => p.Prices.Any(x => x.CurrencyCode == CurrencyCode && x.Amount > 0));

    public PricingPrice? Price(PricingPlan plan, string interval) =>
        plan?.Prices.FirstOrDefault(x => x.CurrencyCode == CurrencyCode && x.BillingInterval == interval);
}

/// <summary>The business's customer payments screen (spec §24): Stripe Connect, deposit policy and payment history.</summary>
public sealed class PaymentsPageViewModel
{
    public bool Enabled { get; init; }

    /// <summary>The plan includes online customer payments.</summary>
    public bool Entitled { get; init; }

    public string? UpgradePlanCode { get; init; }

    public ConnectedAccount? Account { get; init; }

    public required string CurrencyCode { get; init; }

    public required string TimeZoneId { get; init; }

    /// <summary>The template lets this business choose its own deposit policy.</summary>
    public bool CanEditDeposit { get; init; }

    /// <summary>The template has the Deposits capability at all (it may still be off).</summary>
    public bool DepositsActive { get; init; }

    public string DepositMode { get; init; } = "None";

    public decimal? DepositValue { get; init; }

    public required IReadOnlyList<AppointmentPayment> Payments { get; init; }

    public static IReadOnlyList<string> DepositModes { get; } = ["None", "Fixed", "Percent", "Full"];
}

public sealed class DepositSettingsForm
{
    public string Mode { get; set; } = "None";

    public decimal? Value { get; set; }
}

public sealed class RefundForm
{
    public decimal Amount { get; set; }

    public string? Reason { get; set; }
}

/// <summary>One payment with its refunds.</summary>
public sealed class PaymentDetailViewModel
{
    public required AppointmentPayment Payment { get; init; }

    public required IReadOnlyList<PaymentRefund> Refunds { get; init; }

    public bool Enabled { get; init; }
}

/// <summary>The SMS credits page (spec §25–§26): the wallet, the packages on sale and the history.</summary>
public sealed class SmsCreditsPageViewModel
{
    public required Booker.Application.Sms.SmsBalance Balance { get; init; }

    public required IReadOnlyList<Booker.Application.Sms.SmsCreditOffer> Offers { get; init; }

    public required IReadOnlyList<Booker.Application.Sms.SmsCreditTransaction> Transactions { get; init; }

    public required IReadOnlyList<Booker.Application.Sms.SmsCreditPurchase> Purchases { get; init; }

    public required string CurrencyCode { get; init; }

    /// <summary>Stripe is configured for this installation.</summary>
    public bool Enabled { get; init; }

    /// <summary>"success" or "cancelled" after Checkout.</summary>
    public string? CheckoutResult { get; init; }

    /// <summary>The purchase just paid for, if any; the page waits until Stripe's webhook has added its credits.</summary>
    public Booker.Application.Sms.SmsCreditPurchase? Purchase { get; init; }

    public bool Waiting => CheckoutResult == "success" && Purchase is { Status: "Pending" };

    public string? StatusUrl => Purchase is null ? null : "/app/sms/purchases/" + Purchase.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/status";

    /// <summary>Price-per-credit decimals: enough to tell packages apart (£0.035), never fewer than the currency's.</summary>
    public static int PerCreditDecimals => 3;
}
