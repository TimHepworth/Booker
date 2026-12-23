using System.Text.RegularExpressions;
using Booker.Application.Administration;
using Booker.Application.Preferences;
using Booker.Domain.Preferences;
using Booker.IntegrationTests;
using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Booker.EndToEndTests;

/// <summary>
/// Phase 15 accessibility, theme, translation and mobile review of the whole site. Every page a browser can open
/// is read from the application's own endpoint table (so pages added later are swept without a test change):
/// public pages signed out, then every business and administration page signed in as an owner who is also a
/// platform administrator, with the ids of the business's own records. Each page is checked in light, dark and
/// system themes and in English and French, with no serious axe findings, the theme and language applied, no
/// untranslated resource keys showing, and no sideways scrolling at phone width.
/// </summary>
public sealed partial class Phase15SiteSweepTests(BrowserFixture app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Pages a browser does not open directly: downloads, JSON, redirects to Stripe, links with one-time tokens, tooling.</summary>
    private static readonly string[] Skipped =
        ["/export", "/feed", "/status", "/extras", "/packages", "/connect/", "/dev/", "/i18n/", "/health", "{token}", "{step", "/diary/customers", "/diary/appointments/"];

    /// <summary>Pages a business's configuration can turn off (404 then), and the status a page gives by design.</summary>
    private static readonly string[] ConfigurationPages = ["/app/resources", "/app/resource-combinations", "/app/service-areas", "/app/schedule-periods"];

    private static readonly Dictionary<string, int> ExpectedStatus = new(StringComparer.Ordinal)
    {
        ["/access-denied"] = 403,
        ["/account/reset-password"] = 400, // opened without the emailed token
    };

    /// <summary>
    /// Each case is a different kind of business, so that the pages its configuration turns on (resources, service
    /// areas, terms) are swept too: staff only, rooms, visits at the customer's address, and lessons in terms.
    /// </summary>
    [Theory]
    [InlineData(ThemePreference.System, "light", "en-GB", "Hairdressers")]
    [InlineData(ThemePreference.System, "dark", "fr-FR", "MusicRehearsalRooms")]
    [InlineData(ThemePreference.Light, "dark", "fr-FR", "Plumbers")]
    [InlineData(ThemePreference.Dark, "light", "en-GB", "PrivateTutors")]
    public async Task Every_page_is_accessible_themed_translated_and_fits_a_phone(ThemePreference theme, string systemScheme, string culture, string industry)
    {
        var expectedTheme = theme switch { ThemePreference.Light => "light", ThemePreference.Dark => "dark", _ => systemScheme };
        var business = await PublicBusinessSetup.CreateAsync(app.Services, industry, Ct);
        var owner = business.Owner!;
        using (var scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IAdministrationRepository>().GrantPlatformAdministratorAsync(owner.Email.ToUpperInvariant(), Ct);
            await scope.ServiceProvider.GetRequiredService<IUserPreferenceRepository>().SetAsync(owner.UserId, culture, theme, null, Ct);
        }

        var ids = await RecordIdsAsync(business.TenantId);
        var (publicPages, signedInPages) = Pages(ids, business.Slug, business.TenantId);
        var findings = new List<string>();

        // Signed out: the theme comes from the browser's stored choice, the language from the culture cookie.
        var anonymous = await NewPageAsync(systemScheme, culture);
        await anonymous.AddInitScriptAsync($"try {{ localStorage.setItem('kb-theme', '{theme}'); }} catch {{ }}");
        await SweepAsync(anonymous, publicPages, expectedTheme, culture, findings);

        // Signed in: the theme and language come from the account.
        var page = await NewPageAsync(systemScheme, culture);
        await page.GotoAsync("/login");
        await page.Locator("#Email").FillAsync(owner.Email);
        await page.Locator("#Password").FillAsync(owner.Password);
        await page.Locator("form[action='/login'] button[type=submit]").ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/app"));
        await SweepAsync(page, signedInPages, expectedTheme, culture, findings);

        Assert.True(findings.Count == 0, string.Join('\n', findings));
        Assert.True(publicPages.Count >= 8, $"Only {publicPages.Count} public pages were swept.");
        Assert.True(signedInPages.Count >= 35, $"Only {signedInPages.Count} signed-in pages were swept.");
    }

    private async Task<IPage> NewPageAsync(string systemScheme, string culture)
    {
        var page = await app.NewPageAsync(systemScheme);
        await page.Context.AddCookiesAsync([new Cookie
        {
            Name = ".AspNetCore.Culture",
            Value = $"c={culture}|uic={culture}",
            Url = app.BaseAddress.ToString(),
        }]);
        return page;
    }

    private static async Task SweepAsync(IPage page, IReadOnlyList<string> paths, string expectedTheme, string culture, List<string> findings)
    {
        foreach (var path in paths)
        {
            await page.SetViewportSizeAsync(1280, 900);
            var response = await page.GotoAsync(path);
            var expected = ExpectedStatus.GetValueOrDefault(path, 200);
            if (response?.Status == 404 && ConfigurationPages.Any(p => path.StartsWith(p, StringComparison.Ordinal)))
            {
                continue;
            }

            if (response is null || response.Status != expected)
            {
                findings.Add($"{path}: HTTP {response?.Status}, expected {expected}");
                continue;
            }

            await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
            var html = page.Locator("html");
            if (await html.GetAttributeAsync("data-bs-theme") != expectedTheme)
            {
                findings.Add($"{path}: theme {await html.GetAttributeAsync("data-bs-theme")}, expected {expectedTheme}");
            }

            if (await html.GetAttributeAsync("lang") != culture)
            {
                findings.Add($"{path}: lang {await html.GetAttributeAsync("lang")}, expected {culture}");
            }

            // Codes shown on purpose (audit actions, JSON details) are in <code> and are not text to translate.
            var text = await page.EvaluateAsync<string>(
                "() => { const b = document.body.cloneNode(true); b.querySelectorAll('code, pre, kbd, script').forEach(e => e.remove()); return b.textContent; }");
            foreach (Match key in ResourceKey().Matches(text))
            {
                findings.Add($"{path}: untranslated key {key.Value}");
            }

            var results = await page.RunAxe(new AxeRunOptions { RunOnly = new RunOnlyOptions { Type = "tag", Values = ["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa"] } });
            foreach (var violation in results.Violations.Where(v => v.Impact is "serious" or "critical"))
            {
                findings.Add($"{path} ({expectedTheme}, {culture}): {violation.Id} {string.Join(", ", violation.Nodes.Take(2).Select(n => n.Html))}");
            }

            await page.SetViewportSizeAsync(390, 844);
            if (!await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth"))
            {
                findings.Add($"{path}: scrolls sideways on a phone: " + await page.EvaluateAsync<string>(
                    "() => [...document.querySelectorAll('body *')].filter(e => e.getBoundingClientRect().right > window.innerWidth + 1).slice(0, 4).map(e => e.tagName + '.' + e.className).join(' | ')"));
            }
        }
    }

    /// <summary>The GET pages in the endpoint table, with every id replaced by one of the business's own records.</summary>
    private (List<string> Public, List<string> SignedIn) Pages(Dictionary<string, long> ids, string slug, int tenantId)
    {
        var patterns = app.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<Microsoft.AspNetCore.Mvc.Controllers.ControllerActionDescriptor>() is not null
                && e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods.Contains("GET") == true)
            .Select(e => "/" + e.RoutePattern.RawText!.TrimStart('/'))
            .Where(p => !Skipped.Any(s => p.Contains(s, StringComparison.Ordinal)))
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();

        var publicPages = new List<string>();
        var signedIn = new List<string>();
        foreach (var pattern in patterns)
        {
            var path = pattern.Replace("{slug}", slug, StringComparison.Ordinal);
            var parameter = RouteParameter().Match(path);
            if (parameter.Success)
            {
                var table = pattern.StartsWith("/admin/businesses", StringComparison.Ordinal) ? "tenant" : pattern.Split('/')[2];
                if (table == "tenant")
                {
                    path = path.Replace(parameter.Value, tenantId.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
                }
                else if (ids.TryGetValue(table, out var id))
                {
                    path = path.Replace(parameter.Value, id.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
                }
                else
                {
                    continue;
                }
            }

            (path.StartsWith("/app", StringComparison.Ordinal) || path.StartsWith("/admin", StringComparison.Ordinal) || path == "/account/security"
                ? signedIn : publicPages).Add(path);
        }

        return (publicPages, signedIn);
    }

    /// <summary>One record of each kind the business pages show, by the route's first segment.</summary>
    private async Task<Dictionary<string, long>> RecordIdsAsync(int tenantId)
    {
        var queries = new Dictionary<string, string>
        {
            ["customers"] = "SELECT TOP (1) CustomerId FROM dbo.KB_Customers WHERE TenantId = @t",
            ["staff"] = "SELECT TOP (1) StaffId FROM dbo.KB_Staff WHERE TenantId = @t",
            ["services"] = "SELECT TOP (1) ServiceId FROM dbo.KB_Services WHERE TenantId = @t",
            ["resources"] = "SELECT TOP (1) ResourceId FROM dbo.KB_Resources WHERE TenantId = @t",
            ["locations"] = "SELECT TOP (1) LocationId FROM dbo.KB_Locations WHERE TenantId = @t",
        };

        // A customer so that the customer page has a record to show.
        await using var connection = await app.OpenAdminAsync();
        await using (var insert = connection.CreateCommand())
        {
            insert.CommandText = "INSERT dbo.KB_Customers (TenantId, DisplayName, Email, Phone) VALUES (@t, N'Sweep Customer', N'sweep@example.test', N'+447700900123')";
            insert.Parameters.AddWithValue("@t", tenantId);
            await insert.ExecuteNonQueryAsync(Ct);
        }

        var ids = new Dictionary<string, long>();
        foreach (var (key, sql) in queries)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.Parameters.AddWithValue("@t", tenantId);
            if (await command.ExecuteScalarAsync(Ct) is { } value and not DBNull)
            {
                ids[key] = Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        return ids;
    }

    [GeneratedRegex(@"\{[a-zA-Z]+(:[a-z]+)?\}")]
    private static partial Regex RouteParameter();

    /// <summary>A resource key that was shown instead of its text, such as Admin.Nav.Reconciliation.</summary>
    [GeneratedRegex(@"\b[A-Z][A-Za-z]+\.[A-Z][A-Za-z]+\.[A-Z][A-Za-z.]+\b")]
    private static partial Regex ResourceKey();
}
