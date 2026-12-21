using Booker.Application.Entitlements;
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

    /// <summary>The plan most tests run on, so that every capability and limit they exercise is included.</summary>
    public const string AllFeaturesPlan = "Professional";

    /// <summary>
    /// Creates a confirmed user who owns one business, through the same services the web app uses. New businesses
    /// start on the default plan; tests of other features move them to <paramref name="planCode"/> (null keeps the default).
    /// </summary>
    public static async Task<TestOwner> CreateOwnerAsync(IServiceProvider services, string businessName, string? email = null, string? planCode = AllFeaturesPlan)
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
        if (planCode is not null)
        {
            await scope.ServiceProvider.GetRequiredService<SubscriptionService>().ChangePlanAsync(new SubscriptionChange(business.TenantId, planCode));
        }

        return new TestOwner(user.Id, email, Password, business.TenantId, business.Slug);
    }
}
