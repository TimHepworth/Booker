using System.Security.Claims;
using Booker.Domain.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>ASP.NET Core Identity through the KB_SP_ backed stores (ADR-008).</summary>
public sealed class IdentityStoreTests(SqlServerFixture sql)
{
    private IServiceProvider Services => sql.Web.Services;

    [Fact]
    public async Task User_round_trips_through_the_store()
    {
        using var scope = Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<BookerUser>>();
        var email = TestData.NewEmail();
        var user = new BookerUser { UserName = email, Email = email, DisplayName = "Amélie Dupont" };

        Assert.True((await users.CreateAsync(user, TestData.Password)).Succeeded);

        var byEmail = await users.FindByEmailAsync(email.ToUpperInvariant());
        Assert.NotNull(byEmail);
        Assert.Equal(user.Id, byEmail.Id);
        Assert.Equal("Amélie Dupont", byEmail.DisplayName);
        Assert.True(await users.CheckPasswordAsync(byEmail, TestData.Password));
        Assert.False(await users.CheckPasswordAsync(byEmail, "Wrong-Password-1"));
        Assert.NotNull(await users.FindByIdAsync(user.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public async Task Duplicate_email_is_refused()
    {
        using var scope = Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<BookerUser>>();
        var email = TestData.NewEmail();
        Assert.True((await users.CreateAsync(new BookerUser { UserName = email, Email = email, DisplayName = "First" }, TestData.Password)).Succeeded);

        var second = await users.CreateAsync(new BookerUser { UserName = email, Email = email, DisplayName = "Second" }, TestData.Password);

        Assert.False(second.Succeeded);
    }

    [Fact]
    public async Task Claims_tokens_and_platform_roles_are_stored()
    {
        using var scope = Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<BookerUser>>();
        var email = TestData.NewEmail();
        var user = new BookerUser { UserName = email, Email = email, DisplayName = "Claims" };
        Assert.True((await users.CreateAsync(user, TestData.Password)).Succeeded);

        Assert.True((await users.AddClaimAsync(user, new Claim("kb:test", "one"))).Succeeded);
        Assert.True((await users.ReplaceClaimAsync(user, new Claim("kb:test", "one"), new Claim("kb:test", "two"))).Succeeded);
        var claims = await users.GetClaimsAsync(user);
        Assert.Contains(claims, c => c.Type == "kb:test" && c.Value == "two");
        Assert.DoesNotContain(claims, c => c.Value == "one");

        await users.SetAuthenticationTokenAsync(user, "Test", "Token", "secret-value");
        Assert.Equal("secret-value", await users.GetAuthenticationTokenAsync(user, "Test", "Token"));
        await users.RemoveAuthenticationTokenAsync(user, "Test", "Token");
        Assert.Null(await users.GetAuthenticationTokenAsync(user, "Test", "Token"));

        Assert.True((await users.AddToRoleAsync(user, "PlatformAdministrator")).Succeeded);
        Assert.True(await users.IsInRoleAsync(user, "PlatformAdministrator"));
        Assert.True((await users.RemoveFromRoleAsync(user, "PlatformAdministrator")).Succeeded);
        Assert.False(await users.IsInRoleAsync(user, "PlatformAdministrator"));
    }

    [Fact]
    public async Task Stale_concurrency_stamp_is_refused()
    {
        using var scope = Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<BookerUser>>();
        var email = TestData.NewEmail();
        var user = new BookerUser { UserName = email, Email = email, DisplayName = "Original" };
        Assert.True((await users.CreateAsync(user, TestData.Password)).Succeeded);

        var copy = (await users.FindByIdAsync(user.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)))!;
        user.DisplayName = "First change";
        Assert.True((await users.UpdateAsync(user)).Succeeded);

        copy.DisplayName = "Lost update";
        var result = await users.UpdateAsync(copy);
        Assert.False(result.Succeeded);
        Assert.Contains(result.Errors, e => e.Code == "ConcurrencyFailure");
    }

    [Fact]
    public async Task Failed_sign_ins_are_counted_and_lock_the_account()
    {
        using var scope = Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<BookerUser>>();
        var email = TestData.NewEmail();
        var user = new BookerUser { UserName = email, Email = email, DisplayName = "Lockout", EmailConfirmed = true };
        Assert.True((await users.CreateAsync(user, TestData.Password)).Succeeded);

        for (var i = 0; i < 5; i++)
        {
            await users.AccessFailedAsync(user);
        }

        var reloaded = (await users.FindByEmailAsync(email))!;
        Assert.True(await users.IsLockedOutAsync(reloaded));
    }
}
