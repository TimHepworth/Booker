using Booker.Application.Abstractions;
using Booker.Application.Entitlements;
using Booker.Application.Payments;
using Booker.Domain.Exceptions;
using Booker.Domain.Tenancy;
using Booker.Web.Authorization;
using Booker.Domain.Identity;
using Booker.Web.Infrastructure;
using Booker.Web.Localization;
using Booker.Web.Models;
using Booker.Web.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

namespace Booker.Web.Controllers;

/// <summary>
/// The business's KeyBooker subscription (spec §23). New subscriptions go through Stripe Checkout; changes,
/// cancellation and the card go through the Stripe Customer Portal. The plan changes only when Stripe's webhook
/// arrives, never on the redirect back. Requires Subscription.Manage.
/// </summary>
[RequireTenant]
[RequirePermission(Permissions.SubscriptionManage)]
public sealed class BillingController(
    ITenantContext tenant,
    BillingService billing,
    SubscriptionService subscriptions,
    ISubscriptionEntitlementService entitlements,
    UserManager<BookerUser> users,
    IConfiguration settings,
    IStringLocalizer<SharedResource> localizer) : Controller
{
    private static readonly string[] Intervals = ["Month", "Year"];

    [HttpGet("/app/billing")]
    public async Task<IActionResult> Index([FromQuery] string? checkout, CancellationToken cancellationToken)
    {
        var set = await entitlements.GetAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false);
        var plans = await subscriptions.ListPublicPlansAsync(cancellationToken).ConfigureAwait(false);
        var customer = await billing.GetCustomerAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false);
        var invoices = await billing.ListInvoicesAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false);
        return View(new BillingPageViewModel
        {
            Entitlements = set,
            Plans = plans,
            Invoices = invoices,
            CurrencyCode = tenant.Membership.CurrencyCode,
            Enabled = billing.Enabled,
            HasCustomer = customer.StripeCustomerId is not null,
            HasLiveSubscription = customer.LiveSubscriptionId is not null,
            CheckoutResult = checkout is "success" or "cancelled" ? checkout : null,
        });
    }

    [HttpPost("/app/billing/checkout")]
    public async Task<IActionResult> Checkout([FromForm] string plan, [FromForm] string interval, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(plan) || !Intervals.Contains(interval, StringComparer.Ordinal))
        {
            return BadRequest();
        }

        try
        {
            var user = await users.GetUserAsync(User).ConfigureAwait(false);
            var url = await billing.StartAsync(
                tenant.TenantId, tenant.Membership.TenantDisplayName, user?.Email, plan, interval, tenant.Membership.CurrencyCode,
                Absolute("/app/billing?checkout=success"), Absolute("/app/billing?checkout=cancelled"), Absolute("/app/billing"), cancellationToken).ConfigureAwait(false);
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

    [HttpPost("/app/billing/portal")]
    public async Task<IActionResult> Portal(CancellationToken cancellationToken)
    {
        try
        {
            var url = await billing.PortalAsync(tenant.TenantId, Absolute("/app/billing"), cancellationToken).ConfigureAwait(false);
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

    /// <summary>Polled after Checkout until Stripe's webhook has given the business a live subscription.</summary>
    [HttpGet("/app/billing/status")]
    public async Task<IActionResult> Status(CancellationToken cancellationToken)
    {
        var customer = await billing.GetCustomerAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false);
        Response.Headers.CacheControl = "no-store";
        return Json(new { state = customer.LiveSubscriptionId is null ? "Waiting" : "Active" });
    }

    private Uri Absolute(string path) => AppUrl.Absolute(Request, settings, path);

    private RedirectResult Failed(string reasonCode)
    {
        TempData["Toast"] = localizer["Error." + reasonCode].Value;
        return Redirect("/app/billing");
    }
}
