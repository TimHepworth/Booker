using System.Text.RegularExpressions;
using Booker.Application.Auditing;
using Booker.Application.Entitlements;
using Booker.Application.Sms;
using Booker.Application.Templates;
using Booker.Domain.Exceptions;

namespace Booker.Application.Administration;

/// <summary>
/// Platform administration (spec §32): businesses, the industry catalogue, subscription plans and entitlements, SMS
/// pricing, Stripe and notification failures, platform statistics and the audit history. Callers are platform
/// administrators only (checked by the web layer). Every change is audited in the same transaction as the change,
/// by the stored procedure; financial changes (wallet corrections, prices) always need a reason or a Stripe price,
/// so nothing bypasses the financial audit trail. Prices, entitlements and templates are data, so the
/// administrators change them without code changes.
/// </summary>
public sealed partial class AdministrationService(
    IAdministrationRepository repository,
    SubscriptionService subscriptions,
    ISubscriptionEntitlementService entitlements,
    SmsWalletService wallet,
    TemplateImporter importer,
    ITemplateRepository templates,
    TemplateCatalog catalog,
    IAuditLogWriter audit,
    TimeProvider clock)
{
    public const int MaxReasonLength = 400;

    public const int DefaultStatisticsDays = 30;

    public static readonly IReadOnlyList<string> Currencies = ["GBP", "EUR"];

    public static readonly IReadOnlyList<string> TransactionKinds = ["Invoice", "SmsPurchase", "AppointmentPayment"];

    public DateTime StatisticsSince(int days = DefaultStatisticsDays) => clock.GetUtcNow().UtcDateTime.Date.AddDays(-days);

    public Task<PlatformStatistics> GetStatisticsAsync(int days = DefaultStatisticsDays, CancellationToken cancellationToken = default) =>
        repository.GetStatisticsAsync(StatisticsSince(days), cancellationToken);

    // Businesses ------------------------------------------------------------------------------------------------

    public Task<IReadOnlyList<AdminBusinessRow>> ListBusinessesAsync(string? search, CancellationToken cancellationToken = default) =>
        repository.ListBusinessesAsync(Trim(search, 200), 100, cancellationToken);

    public Task<AdminBusiness?> GetBusinessAsync(int tenantId, CancellationToken cancellationToken = default) =>
        repository.GetBusinessAsync(tenantId, cancellationToken);

    /// <summary>A per-business exception to its plan (support goodwill, grandfathering), with a required reason.</summary>
    public async Task SaveOverrideAsync(long adminUserId, int tenantId, string featureKey, bool? enabled, int? limit, string? reason, DateTime? expiresUtc,
        CancellationToken cancellationToken = default)
    {
        var why = Trim(reason, MaxReasonLength) ?? throw new DomainValidationException("Admin.ReasonRequired");
        if (limit is < 0 || (expiresUtc is { } expires && expires <= clock.GetUtcNow().UtcDateTime))
        {
            throw new DomainValidationException("Subscription.OverrideInvalid");
        }

        await subscriptions.SaveOverrideAsync(new EntitlementOverride(tenantId, featureKey, enabled, limit, why, expiresUtc, adminUserId), cancellationToken)
            .ConfigureAwait(false);
    }

    public Task RemoveOverrideAsync(long adminUserId, int tenantId, string featureKey, CancellationToken cancellationToken = default) =>
        subscriptions.DeleteOverrideAsync(tenantId, featureKey, adminUserId, cancellationToken);

    /// <summary>
    /// A correction to a business's SMS credits, with a reason, written to the immutable ledger and the audit log.
    /// The form's one-time key makes a repeated submission harmless.
    /// </summary>
    public Task<SmsAdjustment> AdjustSmsCreditsAsync(long adminUserId, int tenantId, int credits, string? reason, string? requestKey,
        CancellationToken cancellationToken = default)
    {
        var why = Trim(reason, MaxReasonLength) ?? throw new DomainValidationException("Admin.ReasonRequired");
        if (string.IsNullOrWhiteSpace(requestKey) || requestKey.Length > 60 || !KeyPattern().IsMatch(requestKey))
        {
            throw new DomainValidationException("Sms.ReferenceInvalid");
        }

        return wallet.AdjustAsync(tenantId, credits, why, adminUserId, "admin:" + requestKey, cancellationToken);
    }

    // Subscription plans ----------------------------------------------------------------------------------------

    public Task<PlanCatalog> GetPlansAsync(CancellationToken cancellationToken = default) => repository.GetPlansAsync(cancellationToken);

    public async Task UpdatePlanAsync(long adminUserId, PlanSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.IsDefaultForNewTenants && !settings.IsPublic)
        {
            throw new DomainValidationException("Admin.DefaultPlanMustBePublic");
        }

        await repository.UpdatePlanAsync(settings, adminUserId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Changes what a plan includes. Every business on the plan gets the new value: this server's cached entitlements
    /// are dropped at once (others within five minutes), and each business's limits are applied on its next change.
    /// </summary>
    public async Task SavePlanFeatureAsync(long adminUserId, PlanFeatureValue value, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.LimitValue is < 0)
        {
            throw new DomainValidationException("Subscription.OverrideInvalid");
        }

        await repository.SavePlanFeatureAsync(value, adminUserId, cancellationToken).ConfigureAwait(false);
        entitlements.EvictAll();
    }

    /// <summary>A new list price (the previous one stays for existing subscribers). The Stripe price must exist first.</summary>
    public Task<int> AddPlanPriceAsync(long adminUserId, NewPlanPrice price, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(price);
        CheckPrice(price.CurrencyCode, price.Amount, price.StripePriceId, price.StripeProductId, allowZero: true);
        if (price.BillingInterval is not ("Month" or "Year"))
        {
            throw new DomainValidationException("Admin.PriceInvalid");
        }

        return repository.AddPlanPriceAsync(price with { StripePriceId = price.StripePriceId.Trim(), StripeProductId = Trim(price.StripeProductId, 100) },
            adminUserId, cancellationToken);
    }

    // SMS pricing -----------------------------------------------------------------------------------------------

    public Task<SmsPackageCatalog> GetSmsPackagesAsync(CancellationToken cancellationToken = default) => repository.GetSmsPackagesAsync(cancellationToken);

    public Task SaveSmsPackageAsync(long adminUserId, SmsPackageSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var code = settings.Code?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!PackageCodePattern().IsMatch(code) || settings.Credits is < 1 or > 1_000_000)
        {
            throw new DomainValidationException("Admin.PackageInvalid");
        }

        return repository.SaveSmsPackageAsync(settings with { Code = code }, adminUserId, cancellationToken);
    }

    public Task AddSmsPackagePriceAsync(long adminUserId, NewSmsPackagePrice price, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(price);
        CheckPrice(price.CurrencyCode, price.Amount, price.StripePriceId, price.StripeProductId, allowZero: false);
        return repository.AddSmsPackagePriceAsync(price with { StripePriceId = price.StripePriceId.Trim(), StripeProductId = Trim(price.StripeProductId, 100) },
            adminUserId, cancellationToken);
    }

    // Industries and diary templates ----------------------------------------------------------------------------

    public Task<IndustryCatalog> GetIndustriesAsync(CancellationToken cancellationToken = default) => repository.GetIndustriesAsync(cancellationToken);

    public async Task SetIndustryActiveAsync(long adminUserId, string code, bool isActive, CancellationToken cancellationToken = default)
    {
        await repository.SetIndustryActiveAsync(code, isActive, adminUserId, cancellationToken).ConfigureAwait(false);
        catalog.EvictReferenceData();
    }

    public async Task SetCategoryActiveAsync(long adminUserId, string code, bool isActive, CancellationToken cancellationToken = default)
    {
        await repository.SetCategoryActiveAsync(code, isActive, adminUserId, cancellationToken).ConfigureAwait(false);
        catalog.EvictReferenceData();
    }

    /// <summary>
    /// Imports a template file (validated against TEMPLATE_SCHEMA) as a draft, or publishes it at once. A published
    /// version never changes: a change is a new version number. Industries are added by a template file that lists
    /// them, through the generic template capabilities, without code changes.
    /// </summary>
    public async Task<TemplateImportResult> ImportTemplateAsync(long adminUserId, string json, bool publish, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new DomainValidationException("Admin.TemplateFileRequired");
        }

        var result = await importer.ImportAsync(json, publish, adminUserId, cancellationToken).ConfigureAwait(false);
        if (result.Outcome == TemplateImportOutcome.Imported)
        {
            await audit.WriteAsync(new AuditEntry(null, adminUserId, "TemplateVersion.Imported", "TemplateVersion",
                result.TemplateVersionId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                System.Text.Json.JsonSerializer.Serialize(new { template = result.TemplateCode, version = result.VersionNumber, published = publish }),
                ActorKind: "PlatformAdmin"), cancellationToken).ConfigureAwait(false);
        }

        catalog.EvictReferenceData();
        return result;
    }

    public async Task PublishTemplateVersionAsync(long adminUserId, int templateVersionId, CancellationToken cancellationToken = default)
    {
        await templates.PublishAsync(templateVersionId, adminUserId, cancellationToken).ConfigureAwait(false);
        catalog.EvictReferenceData();
    }

    public async Task RetireTemplateVersionAsync(long adminUserId, int templateVersionId, CancellationToken cancellationToken = default)
    {
        await templates.RetireAsync(templateVersionId, adminUserId, cancellationToken).ConfigureAwait(false);
        catalog.EvictReferenceData();
    }

    public Task<string?> ExportTemplateVersionAsync(int templateVersionId, CancellationToken cancellationToken = default) =>
        templates.ExportAsync(templateVersionId, cancellationToken);

    // Failures, usage, transactions and the audit history -------------------------------------------------------

    public Task<IReadOnlyList<AdminWebhookEvent>> ListWebhookEventsAsync(bool failuresOnly, CancellationToken cancellationToken = default) =>
        repository.ListWebhookEventsAsync(failuresOnly, 100, cancellationToken);

    /// <summary>Processes a failed Stripe event again (after the cause is fixed). Processing is idempotent.</summary>
    public Task RequeueWebhookEventAsync(long adminUserId, long id, CancellationToken cancellationToken = default) =>
        repository.RequeueWebhookEventAsync(id, adminUserId, cancellationToken);

    public Task<IReadOnlyList<AdminNotificationFailure>> ListNotificationFailuresAsync(CancellationToken cancellationToken = default) =>
        repository.ListNotificationFailuresAsync(100, cancellationToken);

    public Task<IReadOnlyList<AdminSmsUsage>> ListSmsUsageAsync(int days = DefaultStatisticsDays, CancellationToken cancellationToken = default) =>
        repository.ListSmsUsageAsync(StatisticsSince(days), 100, cancellationToken);

    public Task<IReadOnlyList<AdminTransaction>> ListTransactionsAsync(string? kind, CancellationToken cancellationToken = default) =>
        repository.ListTransactionsAsync(kind is not null && TransactionKinds.Contains(kind) ? kind : null, 100, cancellationToken);

    public Task<IReadOnlyList<AdminAuditEntry>> ListAuditAsync(AuditQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var prefix = Trim(query.ActionPrefix, 100);
        return repository.ListAuditAsync(query with { ActionPrefix = prefix, Take = Math.Clamp(query.Take, 1, 200) }, cancellationToken);
    }

    // -----------------------------------------------------------------------------------------------------------

    private static void CheckPrice(string? currency, decimal amount, string? stripePriceId, string? stripeProductId, bool allowZero)
    {
        if (currency is null || !Currencies.Contains(currency) || amount < 0 || (!allowZero && amount == 0) || amount > 100_000
            || decimal.Round(amount, 2) != amount || stripePriceId is null || !StripePricePattern().IsMatch(stripePriceId.Trim())
            || (!string.IsNullOrWhiteSpace(stripeProductId) && !StripeProductPattern().IsMatch(stripeProductId.Trim())))
        {
            throw new DomainValidationException("Admin.PriceInvalid");
        }
    }

    private static string? Trim(string? value, int max)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed.Length > max ? trimmed[..max] : trimmed;
    }

    [GeneratedRegex("^price_[A-Za-z0-9_]{1,90}$")]
    private static partial Regex StripePricePattern();

    [GeneratedRegex("^prod_[A-Za-z0-9_]{1,90}$")]
    private static partial Regex StripeProductPattern();

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,29}$")]
    private static partial Regex PackageCodePattern();

    [GeneratedRegex("^[A-Za-z0-9-]+$")]
    private static partial Regex KeyPattern();
}
