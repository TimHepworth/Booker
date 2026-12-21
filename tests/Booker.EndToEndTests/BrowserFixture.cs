using Booker.IntegrationTests;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

[assembly: AssemblyFixture(typeof(Booker.EndToEndTests.BrowserFixture))]

namespace Booker.EndToEndTests;

/// <summary>
/// Runs Booker on a real Kestrel port against a fresh test database and drives it with Playwright Chromium.
/// First run on a new machine: build, then install the browser with
///     pwsh tests/Booker.EndToEndTests/bin/Debug/net10.0/playwright.ps1 install chromium
/// or point BOOKER_E2E_CHROMIUM at an existing Chromium executable.
/// </summary>
public sealed class BrowserFixture : IAsyncLifetime
{
    private readonly SqlServerFixture _sql = new();
    private BookerWebFactory? _app;
    private IPlaywright? _playwright;

    public IBrowser Browser { get; private set; } = null!;

    public Uri BaseAddress { get; private set; } = null!;

    public IServiceProvider Services => _app!.Services;

    /// <summary>An administrator connection to the test database (test set-up only).</summary>
    public Task<Microsoft.Data.SqlClient.SqlConnection> OpenAdminAsync() => _sql.OpenAdminAsync();

    public async ValueTask InitializeAsync()
    {
        await _sql.InitializeAsync().ConfigureAwait(false);

        _app = new BookerWebFactory(_sql.AppConnectionString);
        _app.UseKestrel(0);
        _app.StartServer();
        var address = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        BaseAddress = new Uri(address.Replace("[::]", "localhost", StringComparison.Ordinal).Replace("127.0.0.1", "localhost", StringComparison.Ordinal));

        _playwright = await Playwright.CreateAsync().ConfigureAwait(false);
        var executable = Environment.GetEnvironmentVariable("BOOKER_E2E_CHROMIUM");
        Browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = true,
            ExecutablePath = string.IsNullOrWhiteSpace(executable) ? null : executable,
        }).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (Browser is not null)
        {
            await Browser.DisposeAsync().ConfigureAwait(false);
        }

        _playwright?.Dispose();
        if (_app is not null)
        {
            await _app.DisposeAsync().ConfigureAwait(false);
        }

        await _sql.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>A new, isolated browser session (own cookies and local storage).</summary>
    public async Task<IPage> NewPageAsync(string? colorScheme = null)
    {
        var context = await Browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = BaseAddress.ToString(),
            Locale = "en-GB",
            TimezoneId = "Europe/London",
            ColorScheme = colorScheme == "dark" ? ColorScheme.Dark : ColorScheme.Light,
        }).ConfigureAwait(false);
        return await context.NewPageAsync().ConfigureAwait(false);
    }
}
