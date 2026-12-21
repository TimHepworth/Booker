using Booker.Application.Administration;
using Booker.Application.Entitlements;

namespace Booker.Web.Models;

public sealed class AdminBusinessViewModel
{
    public required AdminBusiness Business { get; init; }

    public required EntitlementSet Entitlements { get; init; }

    public required UsageSummary Usage { get; init; }

    public required PlanCatalog Plans { get; init; }

    public required IReadOnlyList<AdminAuditEntry> Audit { get; init; }

    /// <summary>A one-time key for the SMS correction form, so a repeated submission changes nothing.</summary>
    public required string RequestKey { get; init; }
}

public sealed class AdminPriceForm
{
    /// <summary>The plan code (plan prices).</summary>
    public string? Plan { get; set; }

    /// <summary>The package code (SMS prices).</summary>
    public string? Package { get; set; }

    public string? Currency { get; set; }

    public string? Interval { get; set; }

    public decimal? Amount { get; set; }

    public string? StripePriceId { get; set; }

    public string? StripeProductId { get; set; }
}

public sealed class AdminSmsPricingViewModel
{
    public required SmsPackageCatalog Catalog { get; init; }

    public required IReadOnlyList<AdminSmsUsage> Usage { get; init; }

    public DateTime UsageSinceUtc { get; init; }
}

public sealed class AdminTransactionsViewModel
{
    public string? Kind { get; init; }

    public bool AllEvents { get; init; }

    public required IReadOnlyList<AdminTransaction> Transactions { get; init; }

    public required IReadOnlyList<AdminWebhookEvent> WebhookEvents { get; init; }
}

public sealed class AdminLogsViewModel
{
    public int? Business { get; init; }

    public string? Action { get; init; }

    public required IReadOnlyList<AdminAuditEntry> Entries { get; init; }

    public required IReadOnlyList<AdminNotificationFailure> NotificationFailures { get; init; }
}

public sealed class AdminReconciliationViewModel
{
    public required IReadOnlyList<Booker.Application.Payments.ReconciliationIssue> Payments { get; init; }

    public required IReadOnlyList<Booker.Application.Sms.SmsWalletMismatch> Wallets { get; init; }
}
