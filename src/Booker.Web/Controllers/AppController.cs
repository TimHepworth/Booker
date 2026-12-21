using Booker.Application.Abstractions;
using Booker.Web.Configuration;
using Booker.Web.Localization;
using Booker.Web.Models;
using Booker.Web.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Booker.Web.Controllers;

/// <summary>The signed-in application area (/app).</summary>
[Authorize]
[RequireTenant]
public sealed class AppController(
    ITenantContext tenant,
    ConfigurationViewReader configuration,
    Booker.Application.Management.IOnboardingRepository onboarding,
    Booker.Application.Entitlements.ISubscriptionEntitlementService entitlements,
    Booker.Application.Notifications.SmsSettingsService sms,
    Booker.Application.Sms.SmsWalletService wallet,
    TimeProvider clock) : Controller
{
    [HttpGet("/app")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var manages = tenant.HasPermission(Domain.Tenancy.Permissions.BusinessManage);
        return View(new DashboardViewModel
        {
            Membership = tenant.Membership,
            UserDisplayName = User.FindFirst(BookerClaimTypes.DisplayName)?.Value ?? User.Identity?.Name ?? string.Empty,
            DiarySetup = await configuration.DiarySetupAsync(cancellationToken).ConfigureAwait(false),
            CanManageBusiness = manages,
            Onboarding = await onboarding.GetAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false),
            Usage = manages ? await entitlements.GetUsageAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false) : null,
            Entitlements = manages ? await entitlements.GetAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false) : null,
            SmsWarning = tenant.HasPermission(Domain.Tenancy.Permissions.SmsPurchase) ? await SmsWarningAsync(cancellationToken).ConfigureAwait(false) : null,
        });
    }

    private async Task<Booker.Application.Notifications.SmsLowBalanceWarning?> SmsWarningAsync(CancellationToken cancellationToken)
    {
        var settings = await sms.GetAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false);
        var balance = await wallet.GetBalanceAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false);
        var history = await sms.ListHistoryAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false);
        return Booker.Application.Notifications.SmsSettingsService.Warning(settings, balance.AvailableCredits, history, clock.GetUtcNow().UtcDateTime);
    }
}
