using Booker.Application.Auditing;
using Booker.Application.Preferences;
using Booker.Domain.Exceptions;
using Booker.Domain.Tenancy;

namespace Booker.Application.Tenancy;

/// <summary>Switches the user's active business after verifying membership server-side.</summary>
public sealed class BusinessSwitchService(
    ITenantMembershipRepository memberships,
    IUserPreferenceRepository preferences,
    IAuditLogWriter audit)
{
    public async Task<TenantMembership> SwitchAsync(long userId, int tenantId, CancellationToken cancellationToken = default)
    {
        var membership = await memberships.GetMembershipAsync(tenantId, userId, cancellationToken).ConfigureAwait(false)
                         ?? throw new TenantAccessDeniedException();

        await preferences.SetAsync(userId, culture: null, theme: null, lastTenantId: tenantId, cancellationToken).ConfigureAwait(false);
        await audit.WriteAsync(new AuditEntry(tenantId, userId, "Tenant.Switched", "Tenant", tenantId.ToString(System.Globalization.CultureInfo.InvariantCulture)), cancellationToken).ConfigureAwait(false);
        return membership;
    }

    /// <summary>Chooses the business to open at sign-in: the last used one if still valid, otherwise the first.</summary>
    public async Task<int?> ChooseInitialTenantAsync(long userId, CancellationToken cancellationToken = default)
    {
        var prefs = await preferences.GetAsync(userId, cancellationToken).ConfigureAwait(false);
        var businesses = await memberships.ListForUserAsync(userId, cancellationToken).ConfigureAwait(false);

        if (prefs?.LastTenantId is { } last && businesses.Any(b => b.TenantId == last))
        {
            return last;
        }

        return businesses.Count > 0 ? businesses[0].TenantId : null;
    }
}
