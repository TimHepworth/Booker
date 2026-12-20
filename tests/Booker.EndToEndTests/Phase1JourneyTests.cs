using System.Text.RegularExpressions;
using Booker.Infrastructure.Email;
using Booker.IntegrationTests;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Booker.EndToEndTests;

/// <summary>Phase 1 user journeys in a real browser: forms, client-side scripts, theme and language.</summary>
public sealed partial class Phase1JourneyTests(BrowserFixture app)
{
    [Fact]
    public async Task New_owner_registers_confirms_and_reaches_their_dashboard()
    {
        var page = await app.NewPageAsync();
        var email = TestData.NewEmail();

        await page.GotoAsync("/register");
        await page.Locator("#DisplayName").FillAsync("Sam Owner");
        await page.Locator("#Email").FillAsync(email);
        await page.Locator("#Password").FillAsync(TestData.Password);
        await page.Locator("#ConfirmPassword").FillAsync(TestData.Password);
        await page.Locator("#BusinessName").FillAsync("Harbour Lane Studio");
        await page.Locator("#AcceptTerms").CheckAsync();
        await page.Locator("form[action='/register'] button[type=submit]").ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/account/check-email$"));

        var mailbox = app.Services.GetRequiredService<DevelopmentMailbox>();
        var link = ConfirmLink().Match(Assert.Single(mailbox.ListFor(email)).Message.TextBody).Value;
        await page.GotoAsync(new Uri(link).PathAndQuery);
        await Expect(page.Locator("[data-kb-confirmed=true]")).ToBeVisibleAsync();

        await LogInAsync(page, email);
        await Expect(page.Locator("[data-kb-business-name]")).ToHaveTextAsync("Harbour Lane Studio");
    }

    [Fact]
    public async Task Client_side_validation_stops_an_incomplete_registration()
    {
        var page = await app.NewPageAsync();
        await page.GotoAsync("/register");
        await page.Locator("form[action='/register'] button[type=submit]").ClickAsync();

        await Expect(page).ToHaveURLAsync(new Regex("/register$"));
        await Expect(page.Locator(".field-validation-error").First).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Theme_choice_applies_immediately_and_follows_the_user()
    {
        var owner = await TestData.CreateOwnerAsync(app.Services, "Theme Journey");
        var page = await app.NewPageAsync();
        await LogInAsync(page, owner.Email);
        await Expect(page.Locator("html")).ToHaveAttributeAsync("data-bs-theme", "light");

        await page.Locator("[data-kb-theme-toggle]").ClickAsync();
        await page.Locator("[data-kb-theme-value=Dark]").ClickAsync();
        await Expect(page.Locator("html")).ToHaveAttributeAsync("data-bs-theme", "dark");

        // Saved to the account: a fresh browser shows dark from the first paint.
        var other = await app.NewPageAsync();
        await LogInAsync(other, owner.Email);
        await Expect(other.Locator("html")).ToHaveAttributeAsync("data-bs-theme", "dark");
    }

    [Fact]
    public async Task System_theme_follows_the_operating_system()
    {
        var page = await app.NewPageAsync(colorScheme: "dark");
        await page.GotoAsync("/");
        await Expect(page.Locator("html")).ToHaveAttributeAsync("data-bs-theme", "dark");
    }

    [Fact]
    public async Task Language_switch_translates_the_page_and_is_remembered()
    {
        var owner = await TestData.CreateOwnerAsync(app.Services, "Langue Journey");
        var page = await app.NewPageAsync();
        await LogInAsync(page, owner.Email);

        await page.Locator("button[aria-label] .bi-translate").ClickAsync();
        await page.Locator("button[lang=fr-FR]").ClickAsync();
        await Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "fr-FR");

        // A fresh browser whose own language is English still gets the saved French.
        var other = await app.NewPageAsync();
        await LogInAsync(other, owner.Email);
        await Expect(other.Locator("html")).ToHaveAttributeAsync("lang", "fr-FR");
    }

    [Fact]
    public async Task Business_switcher_lists_only_the_users_own_businesses()
    {
        var alice = await TestData.CreateOwnerAsync(app.Services, "Alice Journey");
        await TestData.CreateOwnerAsync(app.Services, "Bob Journey");
        var page = await app.NewPageAsync();
        await LogInAsync(page, alice.Email);

        await page.GotoAsync("/app/businesses");
        await Expect(page.GetByText("Alice Journey").First).ToBeVisibleAsync();
        await Expect(page.GetByText("Bob Journey")).ToHaveCountAsync(0);
    }

    private static async Task LogInAsync(IPage page, string email)
    {
        await page.GotoAsync("/login");
        await page.Locator("#Email").FillAsync(email);
        await page.Locator("#Password").FillAsync(TestData.Password);
        await page.Locator("form[action='/login'] button[type=submit]").ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/app$"));
    }

    [GeneratedRegex(@"https?://\S+/account/confirm-email\?\S+")]
    private static partial Regex ConfirmLink();
}
