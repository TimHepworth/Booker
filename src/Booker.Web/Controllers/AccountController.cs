using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using Booker.Application.Abstractions;
using Booker.Application.Auditing;
using Booker.Application.Preferences;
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
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Localization;

namespace Booker.Web.Controllers;

/// <summary>Business registration and account security (spec §8, §17).</summary>
public sealed class AccountController(
    UserManager<BookerUser> users,
    SignInManager<BookerUser> signIn,
    TenantRegistrationService registration,
    IUserPreferenceRepository preferences,
    IUnitOfWork unitOfWork,
    IEmailSender email,
    IAuditLogWriter audit,
    IStringLocalizer<SharedResource> localizer) : Controller
{
    [HttpGet("/register")]
    public IActionResult Register() => View(new RegisterViewModel());

    [HttpPost("/register")]
    [EnableRateLimiting(RateLimitPolicies.Authentication)]
    public async Task<IActionResult> Register(RegisterViewModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        ValidateChoices(model.TimeZoneId, model.CurrencyCode);
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var culture = CultureInfo.CurrentUICulture.Name;
        var user = new BookerUser { UserName = model.Email.Trim(), Email = model.Email.Trim(), DisplayName = model.DisplayName.Trim() };

        // Owner account and business are created atomically in one SQL transaction.
        await unitOfWork.BeginAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        try
        {
            var created = await users.CreateAsync(user, model.Password).ConfigureAwait(false);
            if (!created.Succeeded)
            {
                await unitOfWork.RollbackAsync(cancellationToken).ConfigureAwait(false);
                AddIdentityErrors(created);
                return View(model);
            }

            await preferences.SetAsync(user.Id, culture, theme: null, lastTenantId: null, cancellationToken).ConfigureAwait(false);
            await registration.RegisterAsync(
                new RegisterBusinessCommand(model.BusinessName, null, model.TimeZoneId, culture, model.CurrencyCode),
                user.Id,
                cancellationToken).ConfigureAwait(false);
            await unitOfWork.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DomainValidationException ex)
        {
            await unitOfWork.RollbackAsync(cancellationToken).ConfigureAwait(false);
            ModelState.AddModelError(string.Empty, localizer["Error." + ex.ReasonCode]);
            return View(model);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }

        await SendConfirmationEmailAsync(user, cancellationToken).ConfigureAwait(false);
        return RedirectToAction(nameof(CheckEmail));
    }

    [HttpGet("/account/check-email")]
    public IActionResult CheckEmail() => View();

    [HttpGet("/account/confirm-email")]
    public async Task<IActionResult> ConfirmEmail(string? userId, string? code)
    {
        if (userId is null || code is null)
        {
            return View("ConfirmEmail", false);
        }

        var user = await users.FindByIdAsync(userId).ConfigureAwait(false);
        if (user is null)
        {
            return View("ConfirmEmail", false);
        }

        string decoded;
        try
        {
            decoded = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(code));
        }
        catch (FormatException)
        {
            return View("ConfirmEmail", false);
        }

        var result = await users.ConfirmEmailAsync(user, decoded).ConfigureAwait(false);
        return View("ConfirmEmail", result.Succeeded);
    }

    [HttpGet("/account/resend-confirmation")]
    public IActionResult ResendConfirmation() => View(new EmailOnlyViewModel());

    [HttpPost("/account/resend-confirmation")]
    [EnableRateLimiting(RateLimitPolicies.Authentication)]
    public async Task<IActionResult> ResendConfirmation(EmailOnlyViewModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var user = await users.FindByEmailAsync(model.Email).ConfigureAwait(false);
        if (user is not null && !user.EmailConfirmed)
        {
            await SendConfirmationEmailAsync(user, cancellationToken).ConfigureAwait(false);
        }

        // Same response whether or not the account exists (no account enumeration).
        return RedirectToAction(nameof(CheckEmail));
    }

    [HttpGet("/login")]
    public IActionResult Login(string? returnUrl) => View(new LoginViewModel { ReturnUrl = returnUrl });

    [HttpPost("/login")]
    [EnableRateLimiting(RateLimitPolicies.Authentication)]
    public async Task<IActionResult> Login(LoginViewModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = await signIn.PasswordSignInAsync(model.Email.Trim(), model.Password, model.RememberMe, lockoutOnFailure: true).ConfigureAwait(false);
        if (result.Succeeded)
        {
            var user = await users.FindByNameAsync(model.Email.Trim()).ConfigureAwait(false);
            if (user is not null)
            {
                await audit.WriteAsync(new AuditEntry(null, user.Id, "User.SignedIn", "User", user.Id.ToString(CultureInfo.InvariantCulture)), cancellationToken).ConfigureAwait(false);
            }

            return Url.IsLocalUrl(model.ReturnUrl) ? LocalRedirect(model.ReturnUrl) : RedirectToAction("Index", "App");
        }

        if (result.IsLockedOut)
        {
            return RedirectToAction(nameof(Lockout));
        }

        ModelState.AddModelError(string.Empty, result.IsNotAllowed ? localizer["Account.Login.NotConfirmed"] : localizer["Account.Login.Invalid"]);
        return View(model);
    }

    [HttpGet("/account/lockout")]
    public IActionResult Lockout() => View();

    [HttpPost("/logout")]
    public async Task<IActionResult> Logout()
    {
        await signIn.SignOutAsync().ConfigureAwait(false);
        return RedirectToAction("Index", "Home");
    }

    [HttpGet("/account/forgot-password")]
    public IActionResult ForgotPassword() => View(new EmailOnlyViewModel());

    [HttpPost("/account/forgot-password")]
    [EnableRateLimiting(RateLimitPolicies.Authentication)]
    public async Task<IActionResult> ForgotPassword(EmailOnlyViewModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var user = await users.FindByEmailAsync(model.Email).ConfigureAwait(false);
        if (user is not null && user.EmailConfirmed)
        {
            var token = await users.GeneratePasswordResetTokenAsync(user).ConfigureAwait(false);
            var code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
            var link = Url.Action(nameof(ResetPassword), "Account", new { code }, Request.Scheme)!;
            await email.SendAsync(new EmailMessage(
                user.Email!,
                localizer["Email.ResetPassword.Subject"],
                localizer["Email.ResetPassword.Html", HtmlEncoder.Default.Encode(link)],
                localizer["Email.ResetPassword.Text", link],
                "PasswordReset"), cancellationToken).ConfigureAwait(false);
        }

        return View("ForgotPasswordConfirmation");
    }

    [HttpGet("/account/reset-password")]
    public IActionResult ResetPassword(string? code)
    {
        if (code is null)
        {
            return BadRequest();
        }

        return View(new ResetPasswordViewModel { Code = code });
    }

    [HttpPost("/account/reset-password")]
    [EnableRateLimiting(RateLimitPolicies.Authentication)]
    public async Task<IActionResult> ResetPassword(ResetPasswordViewModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var user = await users.FindByEmailAsync(model.Email).ConfigureAwait(false);
        if (user is null)
        {
            return View("ResetPasswordConfirmation");
        }

        string token;
        try
        {
            token = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(model.Code));
        }
        catch (FormatException)
        {
            ModelState.AddModelError(string.Empty, localizer["Account.Reset.InvalidLink"]);
            return View(model);
        }

        var result = await users.ResetPasswordAsync(user, token, model.Password).ConfigureAwait(false);
        if (result.Succeeded)
        {
            return View("ResetPasswordConfirmation");
        }

        AddIdentityErrors(result);
        return View(model);
    }

    [Authorize]
    [HttpGet("/account/security")]
    public IActionResult Security() => View(new ChangePasswordViewModel());

    [Authorize]
    [HttpPost("/account/security")]
    public async Task<IActionResult> Security(ChangePasswordViewModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var user = await users.GetUserAsync(User).ConfigureAwait(false);
        if (user is null)
        {
            return Challenge();
        }

        var result = await users.ChangePasswordAsync(user, model.CurrentPassword, model.NewPassword).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            AddIdentityErrors(result);
            return View(model);
        }

        await audit.WriteAsync(new AuditEntry(null, user.Id, "User.PasswordChanged", "User", user.Id.ToString(CultureInfo.InvariantCulture)), cancellationToken).ConfigureAwait(false);
        await signIn.RefreshSignInAsync(user).ConfigureAwait(false);
        TempData["Toast"] = localizer["Account.Security.PasswordChanged"].Value;
        return RedirectToAction(nameof(Security));
    }

    private async Task SendConfirmationEmailAsync(BookerUser user, CancellationToken cancellationToken)
    {
        var token = await users.GenerateEmailConfirmationTokenAsync(user).ConfigureAwait(false);
        var code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
        var link = Url.Action(nameof(ConfirmEmail), "Account", new { userId = user.Id.ToString(CultureInfo.InvariantCulture), code }, Request.Scheme)!;
        await email.SendAsync(new EmailMessage(
            user.Email!,
            localizer["Email.Confirm.Subject"],
            localizer["Email.Confirm.Html", HtmlEncoder.Default.Encode(user.DisplayName), HtmlEncoder.Default.Encode(link)],
            localizer["Email.Confirm.Text", user.DisplayName, link],
            "EmailConfirmation"), cancellationToken).ConfigureAwait(false);
    }

    private void ValidateChoices(string? timeZoneId, string? currencyCode)
    {
        if (!TimeZoneChoices.All.Contains(timeZoneId))
        {
            ModelState.AddModelError(nameof(RegisterViewModel.TimeZoneId), localizer["Error.TimeZoneInvalid"]);
        }

        if (!Currencies.IsSupported(currencyCode))
        {
            ModelState.AddModelError(nameof(RegisterViewModel.CurrencyCode), localizer["Error.CurrencyNotSupported"]);
        }
    }

    private void AddIdentityErrors(IdentityResult result)
    {
        foreach (var error in result.Errors)
        {
            var key = "Identity." + error.Code;
            var text = localizer[key];
            ModelState.AddModelError(string.Empty, text.ResourceNotFound ? localizer["Identity.Generic"] : text);
        }
    }
}
