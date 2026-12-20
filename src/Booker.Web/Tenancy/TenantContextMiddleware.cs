using System.Globalization;
using Booker.Application.Abstractions;
using Booker.Application.Tenancy;
using Booker.Domain.Tenancy;
using Booker.Web.Localization;
using Microsoft.Extensions.Caching.Memory;

namespace Booker.Web.Tenancy;

/// <summary>
/// Resolves the active business for /app requests from the authentication cookie's tenant claim
/// and verifies the user's membership server-side on every request (cached briefly). A tenant id
/// from the browser is never used (spec §9).
/// </summary>
public sealed class TenantContextMiddleware(RequestDelegate next)
{
    internal static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(60);

    public async Task InvokeAsync(HttpContext context, TenantContext tenantContext, ITenantMembershipRepository memberships, IMemoryCache cache)
    {
        ArgumentNullException.ThrowIfNull(context);
        var user = context.User;

        // Status code pages and the exception handler re-execute the pipeline in the same request
        // scope; the tenant was already resolved for this request, so keep it.
        if (!tenantContext.HasTenant
            && user.Identity?.IsAuthenticated == true
            && long.TryParse(user.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var userId)
            && int.TryParse(user.FindFirst(BookerClaimTypes.TenantId)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var tenantId))
        {
            var membership = await cache.GetOrCreateAsync(CacheKey(tenantId, userId), async entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = CacheDuration;
                return await memberships.GetMembershipAsync(tenantId, userId, context.RequestAborted).ConfigureAwait(false);
            }).ConfigureAwait(false);

            if (membership is not null)
            {
                tenantContext.Set(membership);
            }
        }

        await next(context).ConfigureAwait(false);
    }

    public static string CacheKey(int tenantId, long userId) => FormattableString.Invariant($"kb:membership:{tenantId}:{userId}");

    /// <summary>Removes a cached membership after it changes (switch, role change, removal).</summary>
    public static void Evict(IMemoryCache cache, TenantMembership membership)
    {
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(membership);
        cache.Remove(CacheKey(membership.TenantId, membership.UserId));
    }
}
