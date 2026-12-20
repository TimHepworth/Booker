using Booker.Application.Abstractions;
using Booker.Application.Tenancy;
using Booker.Domain.Exceptions;
using Booker.Infrastructure.Data;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>The shared executor, unit of work and SQL error translation against a real database.</summary>
public sealed class DataAccessTests(SqlServerFixture sql)
{
    private IServiceProvider Services => sql.Web.Services;

    [Fact]
    public async Task Rolled_back_unit_of_work_leaves_no_trace()
    {
        var owner = await TestData.CreateOwnerAsync(Services, "Rollback Studio");
        var slug = "rollback-" + Guid.NewGuid().ToString("N")[..8];

        using (var scope = Services.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var tenants = scope.ServiceProvider.GetRequiredService<ITenantRepository>();
            await uow.BeginAsync(cancellationToken: TestContext.Current.CancellationToken);
            await tenants.CreateAsync(new NewTenant(slug, "Never Saved", "Europe/London", "en-GB", "GBP"), owner.UserId, TestContext.Current.CancellationToken);
            Assert.False(await tenants.IsSlugAvailableAsync(slug, TestContext.Current.CancellationToken)); // visible inside the transaction
            await uow.RollbackAsync(TestContext.Current.CancellationToken);
        }

        using (var scope = Services.CreateScope())
        {
            var tenants = scope.ServiceProvider.GetRequiredService<ITenantRepository>();
            Assert.True(await tenants.IsSlugAvailableAsync(slug, TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public async Task Committed_unit_of_work_is_saved()
    {
        var owner = await TestData.CreateOwnerAsync(Services, "Commit Studio");
        var slug = "commit-" + Guid.NewGuid().ToString("N")[..8];

        using (var scope = Services.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var tenants = scope.ServiceProvider.GetRequiredService<ITenantRepository>();
            await uow.BeginAsync(cancellationToken: TestContext.Current.CancellationToken);
            await tenants.CreateAsync(new NewTenant(slug, "Saved", "Europe/London", "fr-FR", "EUR"), owner.UserId, TestContext.Current.CancellationToken);
            await uow.CommitAsync(TestContext.Current.CancellationToken);
        }

        using (var scope = Services.CreateScope())
        {
            var tenants = scope.ServiceProvider.GetRequiredService<ITenantRepository>();
            Assert.False(await tenants.IsSlugAvailableAsync(slug, TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public async Task Duplicate_slug_is_reported_as_a_validation_error()
    {
        var owner = await TestData.CreateOwnerAsync(Services, "Duplicate Studio");
        using var scope = Services.CreateScope();
        var tenants = scope.ServiceProvider.GetRequiredService<ITenantRepository>();

        var error = await Assert.ThrowsAsync<DomainValidationException>(() =>
            tenants.CreateAsync(new NewTenant(owner.Slug, "Copy", "Europe/London", "en-GB", "GBP"), owner.UserId, TestContext.Current.CancellationToken));
        Assert.Equal("SlugUnavailable", error.ReasonCode);
    }

    [Fact]
    public async Task Stale_row_version_is_a_concurrency_conflict()
    {
        var owner = await TestData.CreateOwnerAsync(Services, "Concurrency Studio");
        using var scope = Services.CreateScope();
        var tenants = scope.ServiceProvider.GetRequiredService<ITenantRepository>();
        var tenant = (await tenants.GetAsync(owner.TenantId, TestContext.Current.CancellationToken))!;
        var details = new TenantDetails("Renamed", tenant.TimeZoneId, tenant.DefaultCulture, tenant.CurrencyCode);

        var newVersion = await tenants.UpdateAsync(owner.TenantId, owner.UserId, details, tenant.RowVersion, TestContext.Current.CancellationToken);
        Assert.NotEqual(tenant.RowVersion, newVersion);

        await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            tenants.UpdateAsync(owner.TenantId, owner.UserId, details with { DisplayName = "Again" }, tenant.RowVersion, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Executor_reads_multiple_result_sets()
    {
        var owner = await TestData.CreateOwnerAsync(Services, "Multi Result Studio");
        using var scope = Services.CreateScope();
        var memberships = scope.ServiceProvider.GetRequiredService<ITenantMembershipRepository>();

        var membership = await memberships.GetMembershipAsync(owner.TenantId, owner.UserId, TestContext.Current.CancellationToken);

        Assert.NotNull(membership);
        Assert.Equal("BusinessOwner", membership.RoleCode);
        Assert.Contains("Business.Manage", membership.Permissions);
        Assert.Contains("Subscription.Manage", membership.Permissions);
    }

    [Fact]
    public void Executor_refuses_names_that_are_not_KB_SP_procedures() =>
        Assert.ThrowsAny<ArgumentException>(() => new StoredProcedure("sp_who"));
}
