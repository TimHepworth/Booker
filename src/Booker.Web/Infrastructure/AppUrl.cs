using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace Booker.Web.Infrastructure;

/// <summary>Absolute URLs for Stripe to send people back to. Uses AppUrls:PublicBaseUrl when set (behind a proxy).</summary>
public static class AppUrl
{
    public static Uri Absolute(HttpRequest request, IConfiguration configuration, string path)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(configuration);
        var configured = configuration["AppUrls:PublicBaseUrl"];
        var root = string.IsNullOrWhiteSpace(configured) ? $"{request.Scheme}://{request.Host}" : configured.TrimEnd('/');
        return new Uri(root + path);
    }
}
