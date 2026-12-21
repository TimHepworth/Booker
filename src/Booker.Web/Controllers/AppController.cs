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
    Booker.Application.Dashboard.DashboardService dashboard,
    Booker.Application.Booking.AppointmentBookingService booking,
    CurrentConfiguration currentConfiguration,
    Microsoft.Extensions.Localization.IStringLocalizer<SharedResource> localizer,
    TimeProvider clock) : Controller
{
    [HttpGet("/app")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var manages = tenant.HasPermission(Domain.Tenancy.Permissions.BusinessManage);
        var seesAppointments = tenant.HasPermission(Domain.Tenancy.Permissions.AppointmentsView);
        var buysSms = tenant.HasPermission(Domain.Tenancy.Permissions.SmsPurchase);
        var resolved = await currentConfiguration.GetAsync(cancellationToken).ConfigureAwait(false);
        var features = resolved is null ? Booker.Application.Management.ManagementFeatures.Default : Booker.Application.Management.ManagementFeatures.From(resolved);
        return View(new DashboardViewModel
        {
            Membership = tenant.Membership,
            UserDisplayName = User.FindFirst(BookerClaimTypes.DisplayName)?.Value ?? User.Identity?.Name ?? string.Empty,
            DiarySetup = await configuration.DiarySetupAsync(cancellationToken).ConfigureAwait(false),
            CanManageBusiness = manages,
            Onboarding = await onboarding.GetAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false),
            Usage = manages ? await entitlements.GetUsageAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false) : null,
            Entitlements = manages ? await entitlements.GetAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false) : null,
            SmsWarning = buysSms ? await SmsWarningAsync(cancellationToken).ConfigureAwait(false) : null,
            SmsCredits = buysSms ? (await wallet.GetBalanceAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false)).AvailableCredits : null,
            Summary = seesAppointments ? await dashboard.GetAsync(tenant.TenantId, tenant.Membership.TimeZoneId, cancellationToken).ConfigureAwait(false) : null,
            UsesStaff = features.UsesStaff,
            CanManageAppointments = tenant.HasPermission(Domain.Tenancy.Permissions.AppointmentsManage),
        });
    }

    /// <summary>Confirms a pending appointment straight from the dashboard (spec §33: direct access to relevant actions).</summary>
    [HttpPost("/app/dashboard/appointments/{id:long}/confirm")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Confirm(long id, [FromForm] string? rowVersion, CancellationToken cancellationToken)
    {
        if (!tenant.HasPermission(Domain.Tenancy.Permissions.AppointmentsManage))
        {
            return Forbid();
        }

        byte[]? expected = null;
        try
        {
            expected = string.IsNullOrEmpty(rowVersion) ? null : Convert.FromBase64String(rowVersion);
        }
        catch (FormatException)
        {
        }

        if (expected is not { Length: 8 })
        {
            return BadRequest();
        }

        try
        {
            await booking.ChangeStatusAsync(tenant.TenantId, tenant.UserId, id, expected, "Confirmed",
                cancellationToken: cancellationToken).ConfigureAwait(false);
            TempData["Toast"] = localizer["Dashboard.Confirmed"].Value;
        }
        catch (Domain.Exceptions.BookerException exception) when (exception is Domain.Exceptions.ConcurrencyConflictException
            or Domain.Exceptions.DomainValidationException or Domain.Exceptions.NotFoundException)
        {
            TempData["Toast"] = localizer["Dashboard.ConfirmFailed"].Value;
        }

        return Redirect("/app");
    }

    private async Task<Booker.Application.Notifications.SmsLowBalanceWarning?> SmsWarningAsync(CancellationToken cancellationToken)
    {
        var settings = await sms.GetAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false);
        var balance = await wallet.GetBalanceAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false);
        var history = await sms.ListHistoryAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false);
        return Booker.Application.Notifications.SmsSettingsService.Warning(settings, balance.AvailableCredits, history, clock.GetUtcNow().UtcDateTime);
    }
}
