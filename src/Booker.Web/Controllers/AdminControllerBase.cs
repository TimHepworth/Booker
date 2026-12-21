using System.Globalization;
using System.Security.Claims;
using Booker.Application.Administration;
using Booker.Application.Templates;
using Booker.Domain.Exceptions;
using Booker.Domain.Identity;
using Booker.Web.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

namespace Booker.Web.Controllers;

/// <summary>
/// The platform administration area (/admin, spec §32). Only platform administrators may use it; the business
/// context of the signed-in user plays no part. Every change goes through <see cref="AdministrationService"/>,
/// whose stored procedures write the audit entry in the same transaction.
/// </summary>
[Authorize(Roles = BookerRole.PlatformAdministrator)]
public abstract class AdminControllerBase(AdministrationService administration, IStringLocalizer<SharedResource> localizer) : Controller
{
    protected AdministrationService Administration { get; } = administration;

    protected IStringLocalizer<SharedResource> L { get; } = localizer;

    /// <summary>The administrator's user id, from the verified sign-in cookie.</summary>
    protected long AdminUserId => long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!, CultureInfo.InvariantCulture);

    /// <summary>Runs a change and redirects back with a confirmation, or with the reason it was refused.</summary>
    protected async Task<IActionResult> ChangeAsync(Func<Task> change, string successKey, string returnUrl)
    {
        ArgumentNullException.ThrowIfNull(change);
        try
        {
            await change().ConfigureAwait(false);
            TempData["Toast"] = L[successKey].Value;
        }
        catch (BookerException exception)
        {
            TempData["AdminError"] = ErrorText(exception);
        }
        catch (TemplateValidationException exception)
        {
            TempData["AdminError"] = L["Admin.Templates.Invalid"].Value + " " + string.Join("; ", exception.Errors.Take(5));
        }

        return LocalRedirect(returnUrl);
    }

    protected string ErrorText(BookerException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var text = L["Error." + exception.ReasonCode];
        return text.ResourceNotFound ? L["Admin.Error.Generic"].Value : text.Value;
    }
}
