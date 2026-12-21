using System.Globalization;
using Booker.Application.Abstractions;
using Booker.Application.Configuration;
using Booker.Application.Entitlements;
using Booker.Application.Payments;
using Booker.Domain.Exceptions;
using Booker.Domain.Identity;
using Booker.Domain.Tenancy;
using Booker.Web.Authorization;
using Booker.Web.Configuration;
using Booker.Web.Infrastructure;
using Booker.Web.Localization;
using Booker.Web.Models;
using Booker.Web.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

namespace Booker.Web.Controllers;

/// <summary>
/// Taking payments from the business's own customers (spec §24): Stripe Connect onboarding, the deposit policy
/// the template lets the business choose, payment history and refunds. Requires Financial.Manage.
/// </summary>
[RequireTenant]
[RequirePermission(Permissions.FinancialManage)]
public sealed class PaymentsController(
    ITenantContext tenant,
    CustomerPaymentService payments,
    ISubscriptionEntitlementService entitlements,
    SubscriptionService subscriptions,
    CurrentConfiguration configuration,
    TenantConfigurationService configurationService,
    IUnitOfWork unitOfWork,
    UserManager<BookerUser> users,
    IConfiguration settings,
    IStringLocalizer<SharedResource> localizer) : Controller
{
    internal const string ModePath = "capabilities.Deposits.defaultMode";
    internal const string ValuePath = "capabilities.Deposits.defaultValue";
    private const string Feature = "StripeCustomerPayments";

    [HttpGet("/app/payments")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var set = await entitlements.GetAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false);
        var entitled = set.IsEnabled(Feature);
        string? upgrade = null;
        if (!entitled)
        {
            var plans = await subscriptions.ListPublicPlansAsync(cancellationToken).ConfigureAwait(false);
            upgrade = plans.FirstOrDefault(p => p.Features.Any(f => f.FeatureKey == Feature && f.Enabled))?.Code;
        }

        var resolved = await configuration.GetAsync(cancellationToken).ConfigureAwait(false);
        var template = resolved?.Template;
        var deposits = template?.Capabilities.FirstOrDefault(c => c.Code == "Deposits");
        string mode = "None";
        decimal? value = null;
        if (deposits is not null && resolved is not null)
        {
            var (enabled, parameters) = OverrideApplier.ApplyCapability(deposits, resolved.AppliedOverrides);
            mode = enabled && parameters["defaultMode"]?.GetValue<string>() is { } m ? m : "None";
            value = parameters["defaultValue"]?.GetValue<decimal>();
        }

        return View(new PaymentsPageViewModel
        {
            Enabled = payments.Enabled,
            Entitled = entitled,
            UpgradePlanCode = upgrade,
            Account = await payments.GetAccountAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false),
            CurrencyCode = tenant.Membership.CurrencyCode,
            TimeZoneId = tenant.Membership.TimeZoneId,
            DepositsActive = deposits is not null,
            CanEditDeposit = deposits is not null && template!.AllowsOverride(ModePath) && template.AllowsOverride(ValuePath),
            DepositMode = mode,
            DepositValue = value,
            Payments = entitled ? await payments.ListPaymentsAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false) : [],
        });
    }

    [HttpPost("/app/payments/connect")]
    public async Task<IActionResult> Connect(CancellationToken cancellationToken)
    {
        var set = await entitlements.GetAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false);
        if (!set.IsEnabled(Feature))
        {
            return Failed("Subscription.FeatureNotIncluded");
        }

        try
        {
            var user = await users.GetUserAsync(User).ConfigureAwait(false);
            var url = await payments.StartOnboardingAsync(
                tenant.TenantId, tenant.UserId, user?.Email, null, Absolute("/app/payments/connect/refresh"), Absolute("/app/payments/connect/return"), cancellationToken)
                .ConfigureAwait(false);
            return Redirect(url.ToString());
        }
        catch (DomainValidationException ex)
        {
            return Failed(ex.ReasonCode);
        }
        catch (StripeGatewayException)
        {
            return Failed("Payment.StripeFailed");
        }
    }

    /// <summary>Stripe sends the owner here when onboarding ends; the account is fetched again rather than trusting the redirect.</summary>
    [HttpGet("/app/payments/connect/return")]
    public async Task<IActionResult> ConnectReturn(CancellationToken cancellationToken)
    {
        try
        {
            var account = await payments.RefreshAccountAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false);
            TempData["Toast"] = localizer[account?.CanAcceptPayments == true ? "Payments.Connect.Ready" : "Payments.Connect.Pending"].Value;
        }
        catch (StripeGatewayException)
        {
            TempData["Toast"] = localizer["Error.Payment.StripeFailed"].Value;
        }

        return Redirect("/app/payments");
    }

    /// <summary>Stripe's onboarding link expired: make a fresh one for the account that already exists.</summary>
    [HttpGet("/app/payments/connect/refresh")]
    public async Task<IActionResult> ConnectRefresh(CancellationToken cancellationToken)
    {
        if (await payments.GetAccountAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false) is null)
        {
            return Redirect("/app/payments");
        }

        return await Connect(cancellationToken).ConfigureAwait(false);
    }

    [HttpPost("/app/payments/deposit")]
    public async Task<IActionResult> Deposit([FromForm] DepositSettingsForm form, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(form);
        if (!PaymentsPageViewModel.DepositModes.Contains(form.Mode, StringComparer.Ordinal))
        {
            return Failed("Payments.DepositInvalid");
        }

        var needsValue = form.Mode is "Fixed" or "Percent";
        if (needsValue && (form.Value is not { } amount || amount <= 0 || (form.Mode == "Percent" && amount > 100) || amount > 100000))
        {
            return Failed("Payments.DepositInvalid");
        }

        try
        {
            await unitOfWork.BeginAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            try
            {
                // The value goes first, so the template is never checked with a mode that has no amount.
                var valueJson = needsValue ? form.Value!.Value.ToString(CultureInfo.InvariantCulture) : null;
                await configurationService.SetOverrideAsync(tenant.TenantId, tenant.UserId, ValuePath, valueJson, cancellationToken).ConfigureAwait(false);
                await configurationService.SetOverrideAsync(tenant.TenantId, tenant.UserId, ModePath, $"\"{form.Mode}\"", cancellationToken).ConfigureAwait(false);
                await unitOfWork.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await unitOfWork.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                throw;
            }
        }
        catch (DomainValidationException ex)
        {
            return Failed(ex.ReasonCode);
        }

        TempData["Toast"] = localizer["Payments.DepositSaved"].Value;
        return Redirect("/app/payments");
    }

    [HttpGet("/app/payments/{id:long}")]
    public async Task<IActionResult> Detail(long id, CancellationToken cancellationToken)
    {
        var payment = await payments.GetPaymentAsync(tenant.TenantId, id, cancellationToken).ConfigureAwait(false);
        if (payment is null)
        {
            return NotFound();
        }

        var refunds = await payments.ListRefundsAsync(tenant.TenantId, id, cancellationToken).ConfigureAwait(false);
        return View(new PaymentDetailViewModel { Payment = payment, Refunds = refunds, Enabled = payments.Enabled });
    }

    [HttpPost("/app/payments/{id:long}/refund")]
    public async Task<IActionResult> Refund(long id, [FromForm] RefundForm form, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(form);
        var back = $"/app/payments/{id.ToString(CultureInfo.InvariantCulture)}";
        if (form.Amount <= 0)
        {
            return Failed("Payment.RefundInvalid", back);
        }

        try
        {
            var reason = string.IsNullOrWhiteSpace(form.Reason) ? null : form.Reason.Trim()[..Math.Min(200, form.Reason.Trim().Length)];
            var refund = await payments.RefundAsync(tenant.TenantId, tenant.UserId, id, form.Amount, reason, cancellationToken).ConfigureAwait(false);
            TempData["Toast"] = localizer[refund.StatusCode == "Succeeded" ? "Payments.Refunded" : "Payments.RefundRequested"].Value;
        }
        catch (NotFoundException)
        {
            return NotFound();
        }
        catch (DomainValidationException ex)
        {
            return Failed(ex.ReasonCode, back);
        }

        return Redirect(back);
    }

    private Uri Absolute(string path) => AppUrl.Absolute(Request, settings, path);

    private RedirectResult Failed(string reasonCode, string back = "/app/payments")
    {
        TempData["Toast"] = localizer["Error." + reasonCode].Value;
        return Redirect(back);
    }
}
