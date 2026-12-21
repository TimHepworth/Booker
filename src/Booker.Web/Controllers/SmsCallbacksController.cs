using Booker.Application.Notifications;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Booker.Web.Controllers;

/// <summary>
/// Delivery status callbacks from the SMS provider (spec §27). The provider signs each one over the exact callback
/// URL Booker gave it, which is built from Notifications:PublicBaseUrl, so the signature is checked against that URL
/// rather than whatever a proxy forwarded. Anything not genuine gets 400 and changes nothing; an unknown message is
/// acknowledged so the provider stops retrying.
/// </summary>
[AllowAnonymous]
[IgnoreAntiforgeryToken]
public sealed partial class SmsCallbacksController(
    ISmsProvider provider, NotificationDispatcher dispatcher, IOptions<NotificationOptions> options, ILogger<SmsCallbacksController> logger) : Controller
{
    private const int MaximumBytes = 64 * 1024;

    [HttpPost("/webhooks/sms/{providerCode}")]
    public async Task<IActionResult> Receive(string providerCode, CancellationToken cancellationToken)
    {
        // The provider wants a bare status code, not the HTML status page.
        if (HttpContext.Features.Get<IStatusCodePagesFeature>() is { } statusPages)
        {
            statusPages.Enabled = false;
        }

        if (!string.Equals(providerCode, provider.ProviderCode, StringComparison.OrdinalIgnoreCase))
        {
            return NotFound();
        }

        if (Request.ContentLength > MaximumBytes || !Request.HasFormContentType)
        {
            return BadRequest();
        }

        var form = await Request.ReadFormAsync(cancellationToken).ConfigureAwait(false);
        var values = form.ToDictionary(p => p.Key, p => p.Value.ToString(), StringComparer.Ordinal);
        var url = new Uri(options.Value.PublicBaseUrl.TrimEnd('/') + Request.Path + Request.QueryString);
        if (!provider.TryParseStatusCallback(url, values, Request.Headers["X-Twilio-Signature"].ToString(), out var status))
        {
            LogRejected(logger, provider.ProviderCode);
            return BadRequest();
        }

        await dispatcher.ApplyStatusAsync(status, cancellationToken).ConfigureAwait(false);
        return Ok();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rejected an SMS status callback for {Provider}: the signature or account did not match.")]
    private static partial void LogRejected(ILogger logger, string provider);
}
