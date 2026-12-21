using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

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
        builder.UseSetting("Booker:Jobs:Enabled", "false");
        builder.UseSetting("Logging:LogLevel:Default", "Warning");
        builder.UseSetting("Logging:LogLevel:Booker", "Warning");
    }
}
