using Booker.Application.Administration;
using Booker.Web.Localization;
using Booker.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

namespace Booker.Web.Controllers;

/// <summary>Stripe transactions and webhook failures, reconciliation, notification failures and the audit history (spec §32).</summary>
public sealed class AdminOperationsController(
    AdministrationService administration, Booker.Application.Payments.PaymentReconciliationService reconciliation,
    Booker.Application.Sms.SmsWalletService wallets, IStringLocalizer<SharedResource> localizer)
    : AdminControllerBase(administration, localizer)
{
    /// <summary>Stripe and SMS wallet reconciliation (Phase 15): an empty page means everything agrees.</summary>
    [HttpGet("/admin/reconciliation")]
    public async Task<IActionResult> Reconciliation(CancellationToken cancellationToken) =>
        View("~/Views/Admin/Reconciliation.cshtml", new AdminReconciliationViewModel
        {
            Payments = await reconciliation.CheckAsync(null, cancellationToken).ConfigureAwait(false),
            Wallets = await wallets.ReconcileAsync(null, cancellationToken).ConfigureAwait(false),
        });

    [HttpGet("/admin/transactions")]
    public async Task<IActionResult> Transactions([FromQuery] string? kind, [FromQuery] bool allEvents, CancellationToken cancellationToken) =>
        View("~/Views/Admin/Transactions.cshtml", new AdminTransactionsViewModel
        {
            Kind = kind is not null && AdministrationService.TransactionKinds.Contains(kind) ? kind : null,
            AllEvents = allEvents,
            Transactions = await Administration.ListTransactionsAsync(kind, cancellationToken).ConfigureAwait(false),
            WebhookEvents = await Administration.ListWebhookEventsAsync(!allEvents, cancellationToken).ConfigureAwait(false),
        });

    [HttpPost("/admin/webhooks/{id:long}/requeue")]
    public Task<IActionResult> Requeue(long id, CancellationToken cancellationToken) =>
        ChangeAsync(() => Administration.RequeueWebhookEventAsync(AdminUserId, id, cancellationToken), "Admin.Webhooks.Requeued", "/admin/transactions#kb-webhooks");

    [HttpGet("/admin/logs")]
    public async Task<IActionResult> Logs([FromQuery] int? business, [FromQuery] string? action, [FromQuery] long? before, CancellationToken cancellationToken) =>
        View("~/Views/Admin/Logs.cshtml", new AdminLogsViewModel
        {
            Business = business,
            Action = action,
            Entries = await Administration.ListAuditAsync(new AuditQuery(business, action, before), cancellationToken).ConfigureAwait(false),
            NotificationFailures = before is null ? await Administration.ListNotificationFailuresAsync(cancellationToken).ConfigureAwait(false) : [],
        });
}
