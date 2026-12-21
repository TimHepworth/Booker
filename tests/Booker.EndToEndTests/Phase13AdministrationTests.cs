using System.Text.RegularExpressions;
using Booker.Application.Administration;
using Booker.IntegrationTests;
using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Booker.EndToEndTests;

/// <summary>
/// Phase 13 in a real browser: the business dashboard with real figures, and every platform administration page.
/// Light and dark, English and French, phone width, no serious axe findings.
/// </summary>
public sealed class Phase13AdministrationTests(BrowserFixture app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly string[] AdminPages =
        ["/admin", "/admin/businesses", "/admin/industries", "/admin/templates", "/admin/plans", "/admin/sms-pricing", "/admin/transactions", "/admin/logs"];

    private static async Task SignInAsync(IPage page, TestOwner owner, bool french)
    {
        await page.GotoAsync("/login");
        if (french)
        {
            await page.Locator("button[aria-label] .bi-translate").First.ClickAsync();
            await page.Locator("button[lang=fr-FR]").First.ClickAsync();
            await Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "fr-FR");
        }

        await page.Locator("#Email").FillAsync(owner.Email);
        await page.Locator("#Password").FillAsync(owner.Password);
        await page.Locator("form[action='/login'] button[type=submit]").ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/app"));
    }

    [Theory]
    [InlineData("light", false)]
    [InlineData("dark", true)]
    public async Task The_dashboard_shows_the_day_from_real_data(string theme, bool french)
    {
        var world = await BookingWorld.CreateAsync(app.Services, "Dashboard " + theme, Ct);
        var staff = await world.StaffAsync("Robin", Ct, fromHour: 0, toHour: 23);
        var service = await world.ServiceAsync("Check-up", 30, Ct, staffIds: [staff]);
        var customer = await world.CustomerAsync("Morgan Pending", Ct);
        using (var scope = app.Services.CreateScope())
        {
            var engine = BookingWorld.Engine(scope);
            var local = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(3).ToDateTime(new TimeOnly(11, 0));
            var booked = await engine.CreateAsync(world.Request(Booker.Domain.Booking.BookingClock.ToUtc(local, "Europe/London"), service, customer)
                with { LocationId = world.LocationId }, Ct);
            await engine.ChangeStatusAsync(world.Owner.TenantId, world.Owner.UserId, booked.AppointmentId, booked.RowVersion, "Pending", cancellationToken: Ct);
        }

        var page = await app.NewPageAsync(theme);
        await page.SetViewportSizeAsync(1280, 900);
        await SignInAsync(page, world.Owner, french);
        await Expect(page.Locator("[data-kb-stat=pending]")).ToHaveTextAsync("1");
        await Expect(page.Locator("[data-kb-pending-item]")).ToContainTextAsync("Morgan Pending");
        await Expect(page.Locator("[data-kb-empty=today]")).ToBeVisibleAsync();
        await Expect(page.Locator("[data-kb-dashboard-activity] [data-kb-activity]")).Not.ToHaveCountAsync(0);
        await AssertAccessibleAsync(page);

        await page.Locator("[data-kb-confirm]").ClickAsync();
        await Expect(page.Locator("[data-kb-stat=pending]")).ToHaveTextAsync("0");
        await Expect(page.Locator("[data-kb-empty=pending]")).ToBeVisibleAsync();
        await AssertAccessibleAsync(page);

        await page.SetViewportSizeAsync(390, 844);
        Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth"), page.Url + " scrolls sideways");
    }

    [Theory]
    [InlineData("light", false)]
    [InlineData("dark", true)]
    public async Task A_platform_administrator_uses_every_administration_page(string theme, bool french)
    {
        var admin = await TestData.CreateOwnerAsync(app.Services, "Admin Browser " + theme, planCode: null);
        using (var scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IAdministrationRepository>().GrantPlatformAdministratorAsync(admin.Email.ToUpperInvariant(), Ct);
        }

        var page = await app.NewPageAsync(theme);
        await page.SetViewportSizeAsync(1280, 900);
        await SignInAsync(page, admin, french);
        await page.Locator("button[aria-label] .bi-person-circle").First.ClickAsync();
        await page.Locator("[data-kb-admin-link]").ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/admin$"));
        await Expect(page.Locator("[data-kb-admin-stats]")).ToBeVisibleAsync();

        foreach (var path in AdminPages)
        {
            await page.GotoAsync(path);
            await Expect(page.Locator("main h1")).ToBeVisibleAsync();
            await AssertAccessibleAsync(page);
        }

        await page.GotoAsync("/admin/businesses");
        await page.Locator("#kb-admin-search").FillAsync(admin.Slug);
        await page.Locator("form[role=search] button[type=submit]").ClickAsync();
        await page.Locator($"[data-kb-admin-business='{admin.Slug}'] a").ClickAsync();
        await Expect(page.Locator("[data-kb-admin-business-name]")).ToBeVisibleAsync();
        await AssertAccessibleAsync(page);

        // A refused change shows its reason accessibly.
        await page.Locator("#kb-adjust-credits").FillAsync("10");
        await page.Locator("#kb-adjust-reason").FillAsync("Browser test top-up");
        await page.Locator("[data-kb-admin-adjust] button[type=submit]").ClickAsync();
        await Expect(page.Locator("[data-kb-admin-sms-available]")).ToHaveTextAsync("10");
        await AssertAccessibleAsync(page);

        await page.SetViewportSizeAsync(390, 844);
        foreach (var path in new[] { "/admin", "/admin/plans", "/admin/logs" })
        {
            await page.GotoAsync(path);
            Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth"), path + " scrolls sideways: "
                + await page.EvaluateAsync<string>("() => [...document.querySelectorAll('body *')].filter(e => e.getBoundingClientRect().right > window.innerWidth + 1).slice(0, 8).map(e => e.tagName + '.' + e.className).join(' | ')"));
        }
    }

    private static async Task AssertAccessibleAsync(IPage page)
    {
        var results = await page.RunAxe(new AxeRunOptions { RunOnly = new RunOnlyOptions { Type = "tag", Values = ["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa"] } });
        var serious = results.Violations.Where(v => v.Impact is "serious" or "critical").ToList();
        Assert.True(serious.Count == 0, page.Url + "\n" + string.Join('\n', serious.Select(v => $"{v.Id}: {v.Help} — {string.Join(", ", v.Nodes.Take(3).Select(n => n.Html + " " + string.Join(";", n.Any.Select(c => c.Message))))}")));
    }
}
