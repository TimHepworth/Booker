using Booker.Domain.Tenancy;

namespace Booker.Application.Abstractions;

/// <summary>
/// The active business for the current request, resolved server-side from the authenticated
/// user's verified membership. Never populated from browser input (spec §9).
/// </summary>
public interface ITenantContext
{
    bool HasTenant { get; }

    /// <summary>The active membership. Throws <see cref="Domain.Exceptions.TenantAccessDeniedException"/> when absent.</summary>
    TenantMembership Membership { get; }

    int TenantId { get; }

    long UserId { get; }

    bool HasPermission(string permission);
}

/// <summary>Scoped holder set once per request by the tenant middleware.</summary>
public sealed class TenantContext : ITenantContext
{
    private TenantMembership? _membership;

    public bool HasTenant => _membership is not null;

    public TenantMembership Membership => _membership ?? throw new Domain.Exceptions.TenantAccessDeniedException();

    public int TenantId => Membership.TenantId;

    public long UserId => Membership.UserId;

    public bool HasPermission(string permission) => _membership?.Permissions.Contains(permission) == true;

    public void Set(TenantMembership membership)
    {
        if (_membership is not null)
        {
            throw new InvalidOperationException("The tenant context is already set for this scope.");
        }

        _membership = membership ?? throw new ArgumentNullException(nameof(membership));
    }
}
