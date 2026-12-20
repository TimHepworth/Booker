using System.Text.RegularExpressions;
using Booker.IntegrationTests;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Booker.EndToEndTests;

/// <summary>Phase 2 in a real browser: choosing an industry sets up the diary and the words used, in English and French.</summary>
public sealed class Phase2JourneyTests(BrowserFixture app)
{
    [Fact]
    public async Task Owner_chooses_an_industry_and_sees_its_terms_in_both_languages()
    {
        var owner = await TestData.CreateOwnerAsync(app.Services, "Keys Music School");
        var page = await app.NewPageAsync();
        await LogInAsync(page, owner.Email);
        await Expect(page.Locator("[data-kb-diary-setup-missing]")).ToBeVisibleAsync();

        await page.Locator("[data-kb-diary-setup-missing] a[href='/app/settings']").ClickAsync();
        await page.Locator("#industryId").SelectOptionAsync(new SelectOptionValue { Label = "Music teachers" });
        await page.Locator("form[action='/app/settings/industry'] button[type=submit]").ClickAsync();
        await Expect(page.Locator("[data-kb-current-industry]")).ToContainTextAsync("Music teachers");

        await page.GotoAsync("/app");
        await Expect(page.Locator("[data-kb-industry]")).ToHaveTextAsync("Music teachers");
        await Expect(page.Locator("[data-kb-term='Term.Appointment']")).ToHaveTextAsync("Lessons");
        await Expect(page.Locator("[data-kb-term='Term.Staff']")).ToHaveTextAsync("Instructors");

        await page.Locator("button[aria-label] .bi-translate").ClickAsync();
        await page.Locator("button[lang=fr-FR]").ClickAsync();
        await Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "fr-FR");
        await Expect(page.Locator("[data-kb-industry]")).ToHaveTextAsync("Professeurs de musique");
        await Expect(page.Locator("[data-kb-term='Term.Staff']")).ToHaveTextAsync("Enseignants");
        await Expect(page.Locator("[data-kb-term='Term.Appointment']")).ToHaveTextAsync("Cours");
    }

    private static async Task LogInAsync(IPage page, string email)
    {
        await page.GotoAsync("/login");
        await page.Locator("#Email").FillAsync(email);
        await page.Locator("#Password").FillAsync(TestData.Password);
        await page.Locator("form[action='/login'] button[type=submit]").ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/app$"));
    }
}
