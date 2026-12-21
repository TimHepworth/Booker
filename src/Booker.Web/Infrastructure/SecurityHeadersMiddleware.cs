using System.Security.Cryptography;

namespace Booker.Web.Infrastructure;

/// <summary>
/// Adds a per-request CSP nonce and standard security headers. Inline scripts (the tiny
/// no-flash theme script) must carry the nonce: &lt;script nonce="@Context.CspNonce()"&gt;.
/// </summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    internal const string NonceKey = "kb:csp-nonce";

    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        // A status page (404, 400...) is the same request run again: it keeps the nonce already sent in the header,
        // or its theme script would be blocked and the page would show in the wrong theme (Phase 15 sweep).
        if (context.Items.ContainsKey(NonceKey))
        {
            return next(context);
        }

        var nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(18));
        context.Items[NonceKey] = nonce;

        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            headers.ContentSecurityPolicy =
                $"default-src 'self'; script-src 'self' 'nonce-{nonce}'; style-src 'self'; img-src 'self' data:; " +
                "font-src 'self'; connect-src 'self'; object-src 'none'; base-uri 'self'; frame-ancestors 'none'; " +
                // Forms that pay, subscribe or set up payments are redirected to Stripe's own pages (Phase 10).
                "form-action 'self' https://checkout.stripe.com https://billing.stripe.com https://connect.stripe.com";
            headers.XContentTypeOptions = "nosniff";
            headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            headers.XFrameOptions = "DENY";
            headers["Cross-Origin-Opener-Policy"] = "same-origin";
            headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
            return Task.CompletedTask;
        });

        return next(context);
    }
}

public static class CspNonceExtensions
{
    public static string CspNonce(this HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Items.TryGetValue(SecurityHeadersMiddleware.NonceKey, out var value) && value is string nonce ? nonce : string.Empty;
    }
}
