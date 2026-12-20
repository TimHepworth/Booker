using Booker.Application.Tenancy;
using Booker.Domain.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

internal sealed record TestOwner(long UserId, string Email, string Password, int TenantId, string Slug);

internal static class TestData
{
    public const string Password = "Correct-Horse-9";

    public static string NewEmail() => $"owner-{Guid.NewGuid():N}@example.test";

    /// <summary>Creates a confirmed user who owns one business, through the same services the web app uses.</summary>
    public static async Task<TestOwner> CreateOwnerAsync(IServiceProvider services, string businessName, string? email = null)
    {
        using var scope = services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<BookerUser>>();
        var registration = scope.ServiceProvider.GetRequiredService<TenantRegistrationService>();

        email ??= NewEmail();
        var user = new BookerUser { UserName = email, Email = email, DisplayName = businessName + " owner", EmailConfirmed = true };
        var created = await users.CreateAsync(user, Password);
        Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(e => e.Code)));

        var business = await registration.RegisterAsync(
            new RegisterBusinessCommand(businessName, null, "Europe/London", "en-GB", "GBP"), user.Id);
        return new TestOwner(user.Id, email, Password, business.TenantId, business.Slug);
    }
}
