using Booker.Application.Payments;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>The real Booker.Web composition, pointed at the test database.</summary>
public sealed class BookerWebFactory(string appConnectionString) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Booker", appConnectionString);
        // Acceptance tests sign in many times from one address; the limiter itself has its own test.
        builder.UseSetting("RateLimiting:AuthPermitLimit", "100000");
        builder.UseSetting("RateLimiting:PublicBookingReadPermitLimit", "100000");
        builder.UseSetting("RateLimiting:PublicBookingWritePermitLimit", "100000");
        // Scripted customers submit instantly; the time-to-submit check has its own test.
        builder.UseSetting("Booker:PublicBooking:MinimumSecondsToSubmit", "0");
        builder.UseSetting("Booker:Jobs:Enabled", "false");
        builder.UseSetting("Logging:LogLevel:Default", "Warning");
        builder.UseSetting("Logging:LogLevel:Booker", "Warning");

        // Stripe is on, with placeholder test-only values; the API itself is the in-memory FakeStripe.
        builder.UseSetting("Stripe:SecretKey", "sk_test_placeholder_not_a_real_key");
        builder.UseSetting("Stripe:PlatformWebhookSecret", FakeStripe.PlatformSecret);
        builder.UseSetting("Stripe:ConnectWebhookSecret", FakeStripe.ConnectSecret);
        var prices = new[] { ("Standard", "Month"), ("Standard", "Year"), ("Professional", "Month"), ("Professional", "Year") };
        for (var i = 0; i < prices.Length; i++)
        {
            var (plan, interval) = prices[i];
            builder.UseSetting($"Stripe:Prices:{i}:Plan", plan);
            builder.UseSetting($"Stripe:Prices:{i}:Currency", "GBP");
            builder.UseSetting($"Stripe:Prices:{i}:Interval", interval);
            builder.UseSetting($"Stripe:Prices:{i}:PriceId", PriceId(plan, interval));
            builder.UseSetting($"Stripe:Prices:{i}:ProductId", "prod_test_" + plan.ToLowerInvariant());
        }

        for (var i = 0; i < SmsPackages.Length; i++)
        {
            builder.UseSetting($"Sms:Prices:{i}:Package", SmsPackages[i]);
            builder.UseSetting($"Sms:Prices:{i}:Currency", "GBP");
            builder.UseSetting($"Sms:Prices:{i}:PriceId", SmsPriceId(SmsPackages[i]));
        }

        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<FakeStripe>();
            services.AddSingleton<IStripeBillingGateway>(sp => sp.GetRequiredService<FakeStripe>());
            services.AddSingleton<IConnectedAccountGateway>(sp => sp.GetRequiredService<FakeStripe>());
            services.AddSingleton<ICustomerPaymentGateway>(sp => sp.GetRequiredService<FakeStripe>());
            services.AddSingleton<ICreditPurchaseGateway>(sp => sp.GetRequiredService<FakeStripe>());
            services.AddSingleton<FakeSmsProvider>();
            services.AddSingleton<Booker.Application.Notifications.ISmsProvider>(sp => sp.GetRequiredService<FakeSmsProvider>());
        });
    }

    /// <summary>The seeded SMS packages that get a (fake) Stripe price; Sms2500 is left without one, so it cannot be bought.</summary>
    public static readonly string[] SmsPackages = ["Sms50", "Sms100", "Sms250", "Sms500", "Sms1000"];

    public static string SmsPriceId(string package) => $"price_test_{package.ToLowerInvariant()}";

    public static string PriceId(string plan, string interval) => $"price_test_{plan.ToLowerInvariant()}_{interval.ToLowerInvariant()}";
}
