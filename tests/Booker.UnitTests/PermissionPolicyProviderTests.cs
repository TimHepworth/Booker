using Booker.Application.Abstractions;
using Booker.Domain.Tenancy;
using Booker.Web.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using System.Security.Claims;

namespace Booker.UnitTests;

public sealed class PermissionPolicyProviderTests
{
    [Fact]
    public async Task Permission_policies_are_created_on_demand()
    {
        var provider = new PermissionPolicyProvider(Options.Create(new AuthorizationOptions()));

        var policy = await provider.GetPolicyAsync("Permission:" + Permissions.BusinessManage);

        Assert.NotNull(policy);
        Assert.Contains(policy.Requirements, r => r is PermissionRequirement { Permission: Permissions.BusinessManage });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Handler_uses_the_verified_tenant_membership(bool hasPermission)
    {
        var tenant = new TenantContext();
        tenant.Set(FakeMembershipRepository.Member(1, 1, hasPermission ? [Permissions.BusinessManage] : []));
        var requirement = new PermissionRequirement(Permissions.BusinessManage);
        var context = new AuthorizationHandlerContext([requirement], new ClaimsPrincipal(new ClaimsIdentity("test")), null);

        await new PermissionAuthorizationHandler(tenant).HandleAsync(context);

        Assert.Equal(hasPermission, context.HasSucceeded);
    }
}
