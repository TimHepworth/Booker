using System.Globalization;
using Booker.Application.Abstractions;
using Booker.Application.Tenancy;
using Booker.Domain.Exceptions;
using Booker.Domain.Identity;
using Booker.Domain.Tenancy;
using Booker.Web.Infrastructure;
using Booker.Web.Localization;
using Booker.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

namespace Booker.Web.Controllers;

/// <summary>Lists, creates and switches between the businesses a user belongs to (spec §9).</summary>
[Authorize]
public sealed class BusinessesController(
    ITenantMembershipRepository memberships,
    TenantRegistrationService registration,
    BusinessSwitchService switcher,
    ITenantContext tenant,
    UserManager<BookerUser> users,
    SignInManager<BookerUser> signIn,
    IStringLocalizer<SharedResource> localizer) : Controller
{
    [HttpGet("/app/businesses")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var businesses = await memberships.ListForUserAsync(User.GetUserId(), cancellationToken).ConfigureAwait(false);
        if (businesses.Count == 0)
        {
            return RedirectToAction(nameof(New));
        }

        if (!tenant.HasTenant && businesses.Count == 1)
        {
            // The claim was missing or stale; switch to the only business.
            return await SwitchAndRedirect(businesses[0].TenantId, cancellationToken).ConfigureAwait(false);
        }

        return View(new BusinessListViewModel { Businesses = businesses, ActiveTenantId = tenant.HasTenant ? tenant.TenantId : null });
    }

    [HttpGet("/app/businesses/new")]
    public IActionResult New() => View(new NewBusinessViewModel());

    [HttpPost("/app/businesses/new")]
    public async Task<IActionResult> New(NewBusinessViewModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (!TimeZoneChoices.All.Contains(model.TimeZoneId))
        {
            ModelState.AddModelError(nameof(model.TimeZoneId), localizer["Error.TimeZoneInvalid"]);
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        try
        {
            var created = await registration.RegisterAsync(
                new RegisterBusinessCommand(model.BusinessName, null, model.TimeZoneId, CultureInfo.CurrentUICulture.Name, model.CurrencyCode),
                User.GetUserId(),
                cancellationToken).ConfigureAwait(false);
            return await SwitchAndRedirect(created.TenantId, cancellationToken).ConfigureAwait(false);
        }
        catch (DomainValidationException ex)
        {
            ModelState.AddModelError(string.Empty, localizer["Error." + ex.ReasonCode]);
            return View(model);
        }
    }

    /// <summary>
    /// Switches business. The posted id is only a request: membership is verified server-side and
    /// a business the user doesn't belong to is refused with 403.
    /// </summary>
    [HttpPost("/app/switch-business")]
    public async Task<IActionResult> Switch(int tenantId, CancellationToken cancellationToken)
    {
        try
        {
            return await SwitchAndRedirect(tenantId, cancellationToken).ConfigureAwait(false);
        }
        catch (TenantAccessDeniedException)
        {
            return Forbid();
        }
    }

    private async Task<IActionResult> SwitchAndRedirect(int tenantId, CancellationToken cancellationToken)
    {
        await switcher.SwitchAsync(User.GetUserId(), tenantId, cancellationToken).ConfigureAwait(false);
        var user = await users.GetUserAsync(User).ConfigureAwait(false);
        if (user is null)
        {
            return Challenge();
        }

        // Re-issue the cookie so its tenant claim matches the verified choice.
        await signIn.RefreshSignInAsync(user).ConfigureAwait(false);
        return RedirectToAction("Index", "App");
    }
}
