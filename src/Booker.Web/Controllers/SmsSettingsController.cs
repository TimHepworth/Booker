using System.Globalization;
using Booker.Application.Abstractions;
using Booker.Application.Notifications;
using Booker.Application.Payments;
using Booker.Application.Sms;
using Booker.Domain.Exceptions;
using Booker.Domain.Identity;
using Booker.Domain.Tenancy;
using Booker.Web.Authorization;
using Booker.Web.Infrastructure;
using Booker.Web.Localization;
using Booker.Web.Models;
using Booker.Web.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

namespace Booker.Web.Controllers;

/// <summary>
/// SMS messaging settings (spec §27–§29): which messages go out, reminder lead times, the wording in English and
/// French with a live preview of characters, encoding, segments and credits, the sender id, low-balance thresholds,
/// automatic top-up and the recent messages. For those who buy SMS credits (the owner by default).
/// </summary>
[RequireTenant]
[RequirePermission(Permissions.SmsPurchase)]
public sealed class SmsSettingsController(
    ITenantContext tenant,
    SmsSettingsService settings,
    SmsWalletService wallet,
    SmsCreditService credits,
    UserManager<BookerUser> users,
    TimeProvider clock,
    IConfiguration configuration,
    IStringLocalizer<SharedResource> localizer) : Controller
{
    private const string Page = "/app/sms/settings";

    /// <summary>Sample appointment for previews: next Tuesday at 14:30, business time.</summary>
    private DateTime SampleStartUtc()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(tenant.Membership.TimeZoneId);
        var today = TimeZoneInfo.ConvertTimeFromUtc(clock.GetUtcNow().UtcDateTime, zone).Date;
        var days = ((int)DayOfWeek.Tuesday - (int)today.DayOfWeek + 7) % 7;
        var local = today.AddDays(days == 0 ? 7 : days).AddHours(14.5);
        return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), zone);
    }

    [HttpGet(Page)]
    public async Task<IActionResult> Index([FromQuery] string? card, CancellationToken cancellationToken)
    {
        var current = await settings.GetAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false);
        var templates = await settings.ListTemplatesAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false);
        var history = await settings.ListHistoryAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false);
        var balance = await wallet.GetBalanceAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false);
        var sample = SampleStartUtc();
        return View(new SmsSettingsPageViewModel
        {
            Settings = current,
            Templates = templates,
            Previews = templates.ToDictionary(
                t => (t.Kind, t.Culture),
                t => SmsSettingsService.Preview(t.Body, t.Culture, tenant.Membership.TenantDisplayName, sample, tenant.Membership.TimeZoneId)),
            History = history,
            Offers = await credits.ListOffersAsync(tenant.Membership.CurrencyCode, cancellationToken).ConfigureAwait(false),
            Balance = balance,
            Warning = SmsSettingsService.Warning(current, balance.AvailableCredits, history, clock.GetUtcNow().UtcDateTime),
            CurrencyCode = tenant.Membership.CurrencyCode,
            StripeEnabled = credits.Enabled,
            CardResult = card is "saved" or "cancelled" ? card : null,
        });
    }

    [HttpPost(Page)]
    public Task<IActionResult> Save(
        [FromForm] bool reminders, [FromForm] bool confirmations, [FromForm] bool cancellations, [FromForm] bool reschedules, [FromForm] string? senderId,
        CancellationToken cancellationToken) =>
        RunAsync(() => settings.SaveAsync(
            tenant.TenantId, new SmsSettingsUpdate(reminders, confirmations, cancellations, reschedules, senderId), tenant.UserId, cancellationToken));

    [HttpPost(Page + "/reminders")]
    public Task<IActionResult> AddReminder([FromForm] string? hours, CancellationToken cancellationToken) =>
        RunAsync(() => decimal.TryParse(hours?.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var value)
            ? settings.AddReminderAsync(tenant.TenantId, value, tenant.UserId, cancellationToken)
            : throw new DomainValidationException("Sms.LeadInvalid"));

    [HttpPost(Page + "/reminders/{id:int}/remove")]
    public Task<IActionResult> RemoveReminder(int id, CancellationToken cancellationToken) =>
        RunAsync(() => settings.RemoveReminderAsync(tenant.TenantId, id, tenant.UserId, cancellationToken));

    [HttpPost(Page + "/thresholds")]
    public Task<IActionResult> Thresholds([FromForm] string? thresholds, CancellationToken cancellationToken) =>
        RunAsync(() => settings.SetThresholdsAsync(tenant.TenantId, thresholds, tenant.UserId, cancellationToken));

    [HttpPost(Page + "/templates")]
    public Task<IActionResult> Template([FromForm] string kind, [FromForm] string culture, [FromForm] string? body, [FromForm] bool reset, CancellationToken cancellationToken) =>
        RunAsync(() => settings.SaveTemplateAsync(tenant.TenantId, kind, culture, reset ? null : body, tenant.UserId, cancellationToken), "#kb-sms-wording");

    /// <summary>The live preview while the owner types: the message as sent, characters, encoding, segments and credits.</summary>
    [HttpPost(Page + "/preview")]
    public IActionResult Preview([FromForm] string? template, [FromForm] string? culture)
    {
        if (template?.Length > 1000)
        {
            return BadRequest();
        }

        var preview = SmsSettingsService.Preview(
            template, culture ?? "en-GB", tenant.Membership.TenantDisplayName, SampleStartUtc(), tenant.Membership.TimeZoneId);
        Response.Headers.CacheControl = "no-store";
        return Json(new
        {
            text = preview.Text,
            characters = preview.Info.Characters,
            encoding = preview.Info.Encoding.ToString(),
            segments = preview.Info.Segments,
            credits = preview.Info.Credits,
            nonGsm = preview.Info.NonGsmCharacters,
            summary = Summary(preview),
        });
    }

    [HttpPost(Page + "/auto-top-up")]
    public Task<IActionResult> AutoTopUp(
        [FromForm] bool enabled, [FromForm] int? threshold, [FromForm] string? package, [FromForm] decimal? monthlyLimit, [FromForm] int? maxPerMonth,
        [FromForm] bool notify, [FromForm] bool consent, CancellationToken cancellationToken) =>
        RunAsync(() => enabled && !consent
            ? throw new DomainValidationException("Sms.AutoTopUpConsent")
            : settings.ConfigureAutoTopUpAsync(
                tenant.TenantId, new AutoTopUpUpdate(enabled, threshold, package, monthlyLimit, maxPerMonth, notify), tenant.UserId, cancellationToken),
            "#kb-sms-auto");

    /// <summary>Saves a card for automatic top-up through Stripe Checkout (setup mode); the card is stored by webhook.</summary>
    [HttpPost(Page + "/card")]
    public async Task<IActionResult> Card(CancellationToken cancellationToken)
    {
        try
        {
            var user = await users.GetUserAsync(User).ConfigureAwait(false);
            var url = await settings.StartCardSetupAsync(
                tenant.TenantId, tenant.Membership.TenantDisplayName, user?.Email, tenant.Membership.CurrencyCode,
                AppUrl.Absolute(Request, configuration, Page + "?card=saved#kb-sms-auto"), AppUrl.Absolute(Request, configuration, Page + "?card=cancelled#kb-sms-auto"),
                clock.GetUtcNow().UtcDateTime, cancellationToken).ConfigureAwait(false);
            return Redirect(url.ToString());
        }
        catch (DomainValidationException ex)
        {
            return Back(ex.ReasonCode);
        }
        catch (StripeGatewayException)
        {
            return Back("Billing.StripeFailed");
        }
    }

    private string Summary(SmsPreview preview) =>
        localizer["Sms.Preview.Summary", preview.Info.Characters, localizer["Sms.Encoding." + preview.Info.Encoding].Value, preview.Info.Segments,
            preview.Info.Credits].Value;

    private async Task<IActionResult> RunAsync(Func<Task> action, string anchor = "")
    {
        try
        {
            await action().ConfigureAwait(false);
            TempData["Toast"] = localizer["Sms.Settings.Saved"].Value;
            return Redirect(Page + anchor);
        }
        catch (DomainValidationException ex)
        {
            return Back(ex.ReasonCode, anchor);
        }
    }

    private RedirectResult Back(string reasonCode, string anchor = "")
    {
        TempData["Toast"] = localizer["Error." + reasonCode].Value;
        return Redirect(Page + anchor);
    }
}
