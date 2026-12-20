using System.Globalization;
using System.Security.Claims;
using Booker.Domain.Exceptions;
using Booker.Domain.Identity;
using Booker.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;

namespace Booker.Infrastructure.Identity;

/// <summary>Identity role store for platform roles, backed by KB_SP_Role_* procedures.</summary>
public sealed class BookerRoleStore(IDatabaseExecutor db, IdentityErrorDescriber? describer = null) : IRoleClaimStore<BookerRole>
{
    private readonly IdentityErrorDescriber _describer = describer ?? new IdentityErrorDescriber();

    public async Task<IdentityResult> CreateAsync(BookerRole role, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(role);
        var p = new ParameterBuilder()
            .NVarChar("@Name", role.Name, 256)
            .NVarChar("@NormalizedName", role.NormalizedName, 256)
            .NVarChar("@ConcurrencyStamp", role.ConcurrencyStamp, 256)
            .OutputInt("@RoleId");
        try
        {
            await db.ExecuteNonQueryAsync(KbProcedures.Role.Create, p, cancellationToken).ConfigureAwait(false);
        }
        catch (DuplicateKeyException)
        {
            return IdentityResult.Failed(_describer.DuplicateRoleName(role.Name));
        }

        role.Id = p.GetOutput<int>("@RoleId");
        return IdentityResult.Success;
    }

    public async Task<IdentityResult> UpdateAsync(BookerRole role, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(role);
        var next = Guid.NewGuid().ToString();
        try
        {
            await db.ExecuteNonQueryAsync(KbProcedures.Role.Update,
                new ParameterBuilder()
                    .Int("@RoleId", role.Id)
                    .NVarChar("@ExpectedConcurrencyStamp", role.ConcurrencyStamp, 256)
                    .NVarChar("@Name", role.Name, 256)
                    .NVarChar("@NormalizedName", role.NormalizedName, 256)
                    .NVarChar("@NewConcurrencyStamp", next, 256),
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            return IdentityResult.Failed(_describer.ConcurrencyFailure());
        }
        catch (DuplicateKeyException)
        {
            return IdentityResult.Failed(_describer.DuplicateRoleName(role.Name));
        }

        role.ConcurrencyStamp = next;
        return IdentityResult.Success;
    }

    public async Task<IdentityResult> DeleteAsync(BookerRole role, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(role);
        try
        {
            await db.ExecuteNonQueryAsync(KbProcedures.Role.Delete,
                new ParameterBuilder().Int("@RoleId", role.Id).NVarChar("@ExpectedConcurrencyStamp", role.ConcurrencyStamp, 256),
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            return IdentityResult.Failed(_describer.ConcurrencyFailure());
        }

        return IdentityResult.Success;
    }

    public Task<string> GetRoleIdAsync(BookerRole role, CancellationToken cancellationToken) =>
        Task.FromResult(role.Id.ToString(CultureInfo.InvariantCulture));

    public Task<string?> GetRoleNameAsync(BookerRole role, CancellationToken cancellationToken) => Task.FromResult<string?>(role.Name);

    public Task SetRoleNameAsync(BookerRole role, string? roleName, CancellationToken cancellationToken)
    {
        role.Name = roleName ?? string.Empty;
        return Task.CompletedTask;
    }

    public Task<string?> GetNormalizedRoleNameAsync(BookerRole role, CancellationToken cancellationToken) => Task.FromResult<string?>(role.NormalizedName);

    public Task SetNormalizedRoleNameAsync(BookerRole role, string? normalizedName, CancellationToken cancellationToken)
    {
        role.NormalizedName = normalizedName ?? string.Empty;
        return Task.CompletedTask;
    }

    public Task<BookerRole?> FindByIdAsync(string roleId, CancellationToken cancellationToken) =>
        int.TryParse(roleId, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? db.QuerySingleAsync(KbProcedures.Role.GetById, Map, new ParameterBuilder().Int("@RoleId", id), cancellationToken)
            : Task.FromResult<BookerRole?>(null);

    public Task<BookerRole?> FindByNameAsync(string normalizedRoleName, CancellationToken cancellationToken) =>
        db.QuerySingleAsync(KbProcedures.Role.GetByNormalizedName, Map, new ParameterBuilder().NVarChar("@NormalizedName", normalizedRoleName, 256), cancellationToken);

    public async Task<IList<Claim>> GetClaimsAsync(BookerRole role, CancellationToken cancellationToken = default)
    {
        var claims = await db.QueryAsync(KbProcedures.RoleClaim.List,
            r => new Claim(r.GetString("ClaimType"), r.GetNullableString("ClaimValue") ?? string.Empty),
            new ParameterBuilder().Int("@RoleId", role.Id), cancellationToken).ConfigureAwait(false);
        return claims.ToList();
    }

    public Task AddClaimAsync(BookerRole role, Claim claim, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.RoleClaim.Add,
            new ParameterBuilder().Int("@RoleId", role.Id).NVarChar("@ClaimType", claim.Type, 256).NVarChar("@ClaimValue", claim.Value, 1024), cancellationToken);

    public Task RemoveClaimAsync(BookerRole role, Claim claim, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.RoleClaim.Remove,
            new ParameterBuilder().Int("@RoleId", role.Id).NVarChar("@ClaimType", claim.Type, 256).NVarChar("@ClaimValue", claim.Value, 1024), cancellationToken);

    public void Dispose()
    {
    }

    private static BookerRole Map(DbRecord r) => new()
    {
        Id = r.GetInt32("RoleId"),
        Name = r.GetString("Name"),
        NormalizedName = r.GetString("NormalizedName"),
        ConcurrencyStamp = r.GetString("ConcurrencyStamp"),
    };
}
