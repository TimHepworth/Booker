using Booker.Application.Payments;
using Booker.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Booker.Web.Controllers;

/// <summary>
/// Stripe's webhooks (ARCHITECTURE §10.2): one endpoint for the platform account and one for connected accounts,
/// each checked with its own signing secret. A verified event is stored once and acknowledged at once; the worker
/// processes it. Anything that is not a genuine, recent Stripe event gets 400 and changes nothing.
/// </summary>
[AllowAnonymous]
[IgnoreAntiforgeryToken]
public sealed partial class StripeWebhooksController(StripeWebhookProcessor processor, StripeWorkSignal signal, ILogger<StripeWebhooksController> logger) : Controller
{
    private const int MaximumBytes = 512 * 1024;

    [HttpPost("/webhooks/stripe/platform")]
    public Task<IActionResult> Platform(CancellationToken cancellationToken) => ReceiveAsync(StripeEndpoint.Platform, cancellationToken);

    [HttpPost("/webhooks/stripe/connect")]
    public Task<IActionResult> Connect(CancellationToken cancellationToken) => ReceiveAsync(StripeEndpoint.Connect, cancellationToken);

    private async Task<IActionResult> ReceiveAsync(StripeEndpoint endpoint, CancellationToken cancellationToken)
    {
        if (Request.ContentLength > MaximumBytes)
        {
            return StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        string payload;
        using (var reader = new StreamReader(Request.Body))
        {
            payload = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        }

        if (payload.Length > MaximumBytes)
        {
            return StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        try
        {
            await processor.ReceiveAsync(payload, Request.Headers["Stripe-Signature"].ToString(), endpoint, cancellationToken).ConfigureAwait(false);
        }
        catch (StripeSignatureException exception)
        {
            LogRejected(logger, endpoint, exception.Message);
            return BadRequest();
        }

        signal.Notify();
        return Ok();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rejected a Stripe webhook on the {Endpoint} endpoint: {Reason}")]
    private static partial void LogRejected(ILogger logger, StripeEndpoint endpoint, string reason);
}
