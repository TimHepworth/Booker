using Booker.Application.Abstractions;
using Booker.Application.Tenancy;
using Booker.Domain.Exceptions;
using Booker.Domain.Tenancy;
using Microsoft.Extensions.Options;

namespace Booker.UnitTests;

public sealed class TenancyServiceTests
{
    private static TenantRegistrationService Registration(FakeTenantRepository repository)
    {
        var options = new TenancyOptions();
        options.SupportedCultures.Add("en-GB");
        options.SupportedCultures.Add("fr-FR");
        return new TenantRegistrationService(repository, Options.Create(options));
    }

    [Fact]
    public async Task Registration_creates_the_business_with_a_unique_slug()
    {
        var repository = new FakeTenantRepository();
        repository.TakenSlugs.Add("cafe-elan");

        var result = await Registration(repository).RegisterAsync(new RegisterBusinessCommand("Café Élan", null, "Europe/Paris", "fr-FR", "EUR"), 7, TestContext.Current.CancellationToken);

        Assert.Equal("cafe-elan-2", result.Slug);
        var (tenant, owner) = Assert.Single(repository.Created);
        Assert.Equal(7, owner);
        Assert.Equal("EUR", tenant.CurrencyCode);
        Assert.Equal("fr-FR", tenant.DefaultCulture);
    }

    [Theory]
    [InlineData("X", "Europe/London", "en-GB", "GBP", "BusinessNameInvalid")]
    [InlineData("Good name", "Europe/London", "en-GB", "USD", "CurrencyNotSupported")]
    [InlineData("Good name", "Europe/London", "de-DE", "GBP", "CultureNotSupported")]
    [InlineData("Good name", "Mars/Olympus", "en-GB", "GBP", "TimeZoneInvalid")]
    public async Task Registration_validates_input(string name, string zone, string culture, string currency, string reason)
    {
        var ex = await Assert.ThrowsAsync<DomainValidationException>(() =>
            Registration(new FakeTenantRepository()).RegisterAsync(new RegisterBusinessCommand(name, null, zone, culture, currency), 1, TestContext.Current.CancellationToken));

        Assert.Equal(reason, ex.ReasonCode);
    }

    [Fact]
    public async Task Language_and_currency_are_independent()
    {
        var repository = new FakeTenantRepository();

        await Registration(repository).RegisterAsync(new RegisterBusinessCommand("Salon Lumière", null, "Europe/London", "fr-FR", "GBP"), 1, TestContext.Current.CancellationToken);

        Assert.Equal(("fr-FR", "GBP"), (repository.Created[0].Tenant.DefaultCulture, repository.Created[0].Tenant.CurrencyCode));
    }

    [Fact]
    public async Task Switching_to_a_business_the_user_does_not_belong_to_is_refused()
    {
        var memberships = new FakeMembershipRepository();
        memberships.Memberships.Add(FakeMembershipRepository.Member(1, userId: 10));
        var preferences = new FakePreferenceRepository();
        var audit = new FakeAuditLog();
        var service = new BusinessSwitchService(memberships, preferences, audit);

        await Assert.ThrowsAsync<TenantAccessDeniedException>(() => service.SwitchAsync(10, tenantId: 2, TestContext.Current.CancellationToken));
        Assert.Empty(preferences.Stored);
        Assert.Empty(audit.Entries);
    }

    [Fact]
    public async Task Switching_saves_the_choice_and_audits_it()
    {
        var memberships = new FakeMembershipRepository();
        memberships.Memberships.Add(FakeMembershipRepository.Member(1, userId: 10));
        memberships.Memberships.Add(FakeMembershipRepository.Member(2, userId: 10));
        var preferences = new FakePreferenceRepository();
        var audit = new FakeAuditLog();
        var service = new BusinessSwitchService(memberships, preferences, audit);

        var membership = await service.SwitchAsync(10, 2, TestContext.Current.CancellationToken);

        Assert.Equal(2, membership.TenantId);
        Assert.Equal(2, preferences.Stored[10].LastTenantId);
        Assert.Equal("Tenant.Switched", Assert.Single(audit.Entries).Action);
    }

    [Fact]
    public async Task Initial_business_ignores_a_stale_last_business()
    {
        var memberships = new FakeMembershipRepository();
        memberships.Memberships.Add(FakeMembershipRepository.Member(3, userId: 10));
        var preferences = new FakePreferenceRepository();
        await preferences.SetAsync(10, null, null, lastTenantId: 99, TestContext.Current.CancellationToken);

        var chosen = await new BusinessSwitchService(memberships, preferences, new FakeAuditLog()).ChooseInitialTenantAsync(10, TestContext.Current.CancellationToken);

        Assert.Equal(3, chosen);
    }

    [Fact]
    public void Tenant_context_without_membership_denies_access()
    {
        var context = new TenantContext();

        Assert.False(context.HasTenant);
        Assert.False(context.HasPermission(Permissions.BusinessManage));
        Assert.Throws<TenantAccessDeniedException>(() => context.TenantId);
    }

    [Fact]
    public void Tenant_context_can_only_be_set_once_per_request()
    {
        var context = new TenantContext();
        context.Set(FakeMembershipRepository.Member(1, 1, Permissions.BusinessManage));

        Assert.True(context.HasPermission(Permissions.BusinessManage));
        Assert.False(context.HasPermission(Permissions.SmsPurchase));
        Assert.Throws<InvalidOperationException>(() => context.Set(FakeMembershipRepository.Member(2, 1)));
    }
}
