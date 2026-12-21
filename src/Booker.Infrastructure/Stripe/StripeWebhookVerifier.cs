using System.Text.Json;
using Booker.Application.Payments;
using Microsoft.Extensions.Options;
using Stripe;

namespace Booker.Infrastructure.Stripe;

/// <summary>
/// Verifies a webhook's Stripe-Signature with the endpoint's own signing secret (each endpoint has its own) and a
/// timestamp tolerance, then reads only the event's identity: id, type, account, time and the object it concerns.
/// The payload itself is not trusted or kept; the object is fetched again before anything changes (ADR-016).
/// </summary>
public sealed class StripeWebhookVerifier(IOptions<StripeKeys> keys, TimeProvider clock) : IStripeWebhookVerifier
{
    public StripeWebhookEvent Verify(string payload, string? signatureHeader, StripeEndpoint endpoint)
    {
        ArgumentNullException.ThrowIfNull(payload);
        var secret = endpoint == StripeEndpoint.Platform ? keys.Value.PlatformWebhookSecret : keys.Value.ConnectWebhookSecret;
        if (string.IsNullOrEmpty(secret))
        {
            throw new StripeSignatureException("No signing secret is configured for this endpoint.");
        }

        if (string.IsNullOrEmpty(signatureHeader))
        {
            throw new StripeSignatureException("The Stripe-Signature header is missing.");
        }

        try
        {
            EventUtility.ValidateSignature(payload, signatureHeader, secret, keys.Value.WebhookToleranceSeconds, clock.GetUtcNow().ToUnixTimeSeconds());
        }
        catch (StripeException exception)
        {
            throw new StripeSignatureException("The signature is not valid.", exception);
        }

        try
        {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            var data = root.GetProperty("data").GetProperty("object");
            var account = root.TryGetProperty("account", out var accountValue) && accountValue.ValueKind == JsonValueKind.String ? accountValue.GetString() : null;
            if (endpoint == StripeEndpoint.Connect && account is null)
            {
                throw new StripeSignatureException("A Connect event must name its account.");
            }

            return new StripeWebhookEvent(
                root.GetProperty("id").GetString() ?? throw new StripeSignatureException("The event has no id."),
                root.GetProperty("type").GetString() ?? throw new StripeSignatureException("The event has no type."),
                endpoint,
                endpoint == StripeEndpoint.Connect ? account : null,
                DateTimeOffset.FromUnixTimeSeconds(root.GetProperty("created").GetInt64()).UtcDateTime,
                root.TryGetProperty("api_version", out var version) && version.ValueKind == JsonValueKind.String ? version.GetString() : null,
                data.TryGetProperty("object", out var type) && type.ValueKind == JsonValueKind.String ? type.GetString() : null,
                data.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString() : null);
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new StripeSignatureException("The event could not be read.", exception);
        }
    }
}
