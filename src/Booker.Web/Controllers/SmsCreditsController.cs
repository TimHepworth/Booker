using Booker.Application.Abstractions;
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
/// Prepaid SMS credits (spec §25–§26): the balance, the packages with their quantity discounts, purchase through
/// Stripe Checkout and the history. Credits are added only when Stripe's webhook confirms payment, never on the
/// redirect back. Requires Sms.Purchase.
/// </summary>
[RequireTenant]
[RequirePermission(Permissions.SmsPurchase)]
public sealed class SmsCreditsController(
    ITenantContext tenant,
    SmsWalletService wallet,
    SmsCreditService credits,
    UserManager<BookerUser> users,
    IConfiguration settings,
    IStringLocalizer<SharedResource> localizer) : Controller
{
    [HttpGet("/app/sms")]
    public async Task<IActionResult> Index([FromQuery] string? checkout, [FromQuery] long? purchase, CancellationToken cancellationToken)
    {
        var balance = await wallet.GetBalanceAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false);
        var offers = await credits.ListOffersAsync(tenant.Membership.CurrencyCode, cancellationToken).ConfigureAwait(false);
        var transactions = await wallet.ListTransactionsAsync(tenant.TenantId, 50, null, cancellationToken).ConfigureAwait(false);
        var purchases = await credits.ListPurchasesAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false);
        var current = purchase is { } id ? await credits.GetPurchaseAsync(tenant.TenantId, id, cancellationToken).ConfigureAwait(false) : null;
        return View(new SmsCreditsPageViewModel
        {
            Balance = balance,
            Offers = offers,
            Transactions = transactions,
            Purchases = purchases,
            CurrencyCode = tenant.Membership.CurrencyCode,
            Enabled = credits.Enabled,
            CheckoutResult = checkout is "success" or "cancelled" ? checkout : null,
            Purchase = current,
        });
    }

    [HttpPost("/app/sms/buy")]
    public async Task<IActionResult> Buy([FromForm] string package, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(package) || package.Length > 30)
        {
            return BadRequest();
        }

        try
        {
            var user = await users.GetUserAsync(User).ConfigureAwait(false);
            var url = await credits.StartPurchaseAsync(
                tenant.TenantId, tenant.Membership.TenantDisplayName, user?.Email, tenant.UserId, package, tenant.Membership.CurrencyCode,
                id => Absolute("/app/sms?checkout=success&purchase=" + id.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                Absolute("/app/sms?checkout=cancelled"), cancellationToken).ConfigureAwait(false);
            return Redirect(url.ToString());
        }
        catch (DomainValidationException ex)
        {
            return Failed(ex.ReasonCode);
        }
        catch (StripeGatewayException)
        {
            return Failed("Billing.StripeFailed");
        }
    }

    /// <summary>Polled after Checkout until Stripe's webhook has added the purchase's credits.</summary>
    [HttpGet("/app/sms/purchases/{id:long}/status")]
    public async Task<IActionResult> Status(long id, CancellationToken cancellationToken)
    {
        var purchase = await credits.GetPurchaseAsync(tenant.TenantId, id, cancellationToken).ConfigureAwait(false);
        if (purchase is null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "no-store";
        return Json(new { state = purchase.Status == "Pending" ? "Waiting" : purchase.Status });
    }

    private Uri Absolute(string path) => AppUrl.Absolute(Request, settings, path);

    private RedirectResult Failed(string reasonCode)
    {
        TempData["Toast"] = localizer["Error." + reasonCode].Value;
        return Redirect("/app/sms");
    }
}
