using Booker.Application.Preferences;
using Booker.Application.Tenancy;
using Booker.Domain.Exceptions;
using Booker.Domain.Preferences;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>Two businesses must never see or change each other's data (spec §6, Phase 1 acceptance).</summary>
public sealed class TenantIsolationTests(SqlServerFixture sql)
{
    private IServiceProvider Services => sql.Web.Services;

    [Fact]
    public async Task A_user_only_sees_their_own_businesses()
    {
        var alice = await TestData.CreateOwnerAsync(Services, "Alice Salon");
        var bob = await TestData.CreateOwnerAsync(Services, "Bob Garage");
        using var scope = Services.CreateScope();
        var memberships = scope.ServiceProvider.GetRequiredService<ITenantMembershipRepository>();

        var aliceBusinesses = await memberships.ListForUserAsync(alice.UserId, TestContext.Current.CancellationToken);

        Assert.Single(aliceBusinesses);
        Assert.Equal(alice.TenantId, aliceBusinesses[0].TenantId);
        Assert.DoesNotContain(aliceBusinesses, b => b.TenantId == bob.TenantId);
        Assert.Null(await memberships.GetMembershipAsync(bob.TenantId, alice.UserId, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Switching_to_another_owners_business_is_refused()
    {
        var alice = await TestData.CreateOwnerAsync(Services, "Alice Clinic");
        var bob = await TestData.CreateOwnerAsync(Services, "Bob Studio");
        using var scope = Services.CreateScope();
        var switcher = scope.ServiceProvider.GetRequiredService<BusinessSwitchService>();

        await Assert.ThrowsAsync<TenantAccessDeniedException>(() => switcher.SwitchAsync(alice.UserId, bob.TenantId, TestContext.Current.CancellationToken));
        Assert.Equal(alice.TenantId, (await switcher.SwitchAsync(alice.UserId, alice.TenantId, TestContext.Current.CancellationToken)).TenantId);
    }

    [Fact]
    public async Task Updating_another_owners_business_is_refused_by_the_database()
    {
        var alice = await TestData.CreateOwnerAsync(Services, "Alice Tutors");
        var bob = await TestData.CreateOwnerAsync(Services, "Bob Tutors");
        using var scope = Services.CreateScope();
        var tenants = scope.ServiceProvider.GetRequiredService<ITenantRepository>();
        var bobsBusiness = (await tenants.GetAsync(bob.TenantId, TestContext.Current.CancellationToken))!;

        await Assert.ThrowsAsync<TenantAccessDeniedException>(() => tenants.UpdateAsync(
            bob.TenantId, alice.UserId, new TenantDetails("Hijacked", "Europe/London", "en-GB", "GBP"), bobsBusiness.RowVersion, TestContext.Current.CancellationToken));

        var unchanged = (await tenants.GetAsync(bob.TenantId, TestContext.Current.CancellationToken))!;
        Assert.Equal("Bob Tutors", unchanged.DisplayName);
    }

    [Fact]
    public async Task Last_business_preference_cannot_point_at_another_owners_business()
    {
        var alice = await TestData.CreateOwnerAsync(Services, "Alice Gym");
        var bob = await TestData.CreateOwnerAsync(Services, "Bob Gym");
        using var scope = Services.CreateScope();
        var preferences = scope.ServiceProvider.GetRequiredService<IUserPreferenceRepository>();

        await Assert.ThrowsAsync<TenantAccessDeniedException>(() =>
            preferences.SetAsync(alice.UserId, culture: null, theme: null, lastTenantId: bob.TenantId, TestContext.Current.CancellationToken));

        await preferences.SetAsync(alice.UserId, "fr-FR", ThemePreference.Dark, lastTenantId: null, TestContext.Current.CancellationToken);
        var saved = (await preferences.GetAsync(alice.UserId, TestContext.Current.CancellationToken))!;
        Assert.Equal("fr-FR", saved.PreferredCulture);
        Assert.Equal(ThemePreference.Dark, saved.Theme);
        Assert.Equal(alice.TenantId, saved.LastTenantId);
    }
}
