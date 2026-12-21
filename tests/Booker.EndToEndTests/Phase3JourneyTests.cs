using System.Text.RegularExpressions;
using Booker.IntegrationTests;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Booker.EndToEndTests;

/// <summary>
/// Phase 3 acceptance in a real browser: a salon and a driving instructor complete the same onboarding wizard and use
/// the same management screens, with different terms and fields; the wizard resumes; French pages fit a phone screen.
/// </summary>
public sealed class Phase3JourneyTests(BrowserFixture app)
{
    [Fact]
    public async Task Salon_owner_completes_onboarding_and_manages_clients_with_salon_fields()
    {
        var owner = await TestData.CreateOwnerAsync(app.Services, "Cut Above Salon");
        var page = await app.NewPageAsync();
        await LogInAsync(page, owner.Email);

        await page.Locator("[data-kb-onboarding-continue]").ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/app/onboarding/3$"));
        await page.Locator("#industryId").SelectOptionAsync(new SelectOptionValue { Label = "Hairdressers" });
        await ContinueAsync(page);

        await Expect(page.Locator("[data-kb-template-features]")).ToContainTextAsync("Stylists");
        await Expect(page.Locator("[data-kb-template-features]")).ToContainTextAsync("Time before and after");
        await ContinueAsync(page);

        // Opening hours: Monday to Friday are ticked by default; add Saturday morning.
        var saturday = page.Locator("[data-kb-day='6']");
        await saturday.Locator("input[type=checkbox]").CheckAsync();
        await saturday.Locator("input[name$='.Start']").FillAsync("09:00");
        await saturday.Locator("input[name$='.End']").FillAsync("13:00");
        await ContinueAsync(page);

        // The owner is already a stylist; add one more.
        await Expect(page.Locator("[data-kb-staff]")).ToHaveCountAsync(1);
        await page.Locator("#newName").FillAsync("Jo Stylist");
        await page.Locator("form[action='/app/onboarding/6'] button:has-text('Add')").ClickAsync();
        await Expect(page.Locator("[data-kb-staff]")).ToHaveCountAsync(2);
        await page.Locator("form[action='/app/onboarding/6']:not(:has(#newName)) button").ClickAsync();

        // Template services, named in the owner's language; untick one and price the rest.
        await Expect(page.Locator("[data-kb-template-service]")).ToHaveCountAsync(4);
        await page.Locator("[data-kb-template-service='Treatment'] input[type=checkbox]").UncheckAsync();
        await page.Locator("[data-kb-template-service='CutAndFinish'] input[name$='.Price']").FillAsync("32.50");
        await page.Locator("[data-kb-template-service='Colour'] input[name$='.Price']").FillAsync("75");
        await page.Locator("form[action='/app/onboarding/7'] button[type=submit]").ClickAsync();

        await Expect(page.Locator("[data-kb-rule='bookingRules.minNoticeMinutes'] input")).ToHaveValueAsync("60");
        await Expect(page.Locator("[data-kb-rule='capabilities.Buffers.cleanupMinutes']")).ToBeVisibleAsync();
        await page.Locator("[data-kb-rule='bookingRules.minNoticeMinutes'] input").FillAsync("120");
        await ContinueAsync(page);

        await Expect(page.Locator("[data-kb-summary]")).ToContainTextAsync("3");
        await page.Locator("form[action='/app/onboarding/9'] button").ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/app$"));
        await Expect(page.Locator("[data-kb-onboarding-card]")).ToHaveCountAsync(0);

        // Navigation uses the salon's words; services were created with buffers and both stylists.
        await Expect(page.Locator("[data-kb-nav='staff']")).ToHaveTextAsync("Stylists");
        await Expect(page.Locator("[data-kb-nav='services']")).ToHaveTextAsync("Treatments");
        await Expect(page.Locator("[data-kb-nav='resources']")).ToHaveCountAsync(0);
        await page.Locator("[data-kb-nav='services']").ClickAsync();
        await Expect(page.Locator("[data-kb-service]")).ToHaveCountAsync(3);
        await page.Locator("[data-kb-service='Colour']").ClickAsync();
        await Expect(page.Locator("#Form_CleanupMinutes")).ToHaveValueAsync("10");
        await Expect(page.Locator("[data-kb-staff-assignment] input:checked")).ToHaveCountAsync(2);

        // Clients have the salon's custom fields and no address or recipients.
        await page.Locator("[data-kb-nav='customers']").ClickAsync();
        await page.Locator("[data-kb-new]").ClickAsync();
        await Expect(page.Locator("[data-kb-field='Allergies']")).ToBeVisibleAsync();
        await Expect(page.Locator("[data-kb-address]")).ToHaveCountAsync(0);
        await page.Locator("#Form_DisplayName").FillAsync("Alice Example");
        await page.Locator("#Form_Email").FillAsync("alice@example.test");
        await page.Locator("#field_Allergies").FillAsync("Ammonia");
        await page.Locator("[data-kb-customer-form] button[type=submit]").ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/app/customers/\\d+$"));
        await Expect(page.Locator("#field_Allergies")).ToHaveValueAsync("Ammonia");
        await Expect(page.Locator("[data-kb-recipients]")).ToHaveCountAsync(0);
        await Expect(page.Locator("[data-kb-history-entry='Customer.Created']")).ToBeVisibleAsync();

        await page.Locator("#note_body").FillAsync("Prefers mornings");
        await page.Locator("form[action$='/notes'] button").ClickAsync();
        await Expect(page.Locator("[data-kb-note]")).ToContainTextAsync("Prefers mornings");

        await page.Locator("[data-kb-nav='customers']").ClickAsync();
        await page.Locator("#q").FillAsync("alice");
        await page.Locator("[data-kb-customer-search] button").ClickAsync();
        await Expect(page.Locator("[data-kb-customer]")).ToHaveCountAsync(1);
    }

    [Fact]
    public async Task Driving_instructor_resumes_onboarding_and_manages_students_with_the_same_screens()
    {
        var owner = await TestData.CreateOwnerAsync(app.Services, "Clear Road Driving");
        var page = await app.NewPageAsync();
        await LogInAsync(page, owner.Email);

        await page.Locator("[data-kb-onboarding-continue]").ClickAsync();
        await page.Locator("#industryId").SelectOptionAsync(new SelectOptionValue { Label = "Driving instructors" });
        await ContinueAsync(page);
        await Expect(page.Locator("[data-kb-template-features]")).ToContainTextAsync("Students");
        await ContinueAsync(page);
        await ContinueAsync(page); // default opening hours

        // Leave and come back: the wizard resumes at the team step.
        await page.GotoAsync("/app");
        await Expect(page.Locator("[data-kb-onboarding-card]")).ToContainTextAsync("4");
        await page.Locator("[data-kb-onboarding-continue]").ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/app/onboarding/6$"));
        await Expect(page.Locator("[data-kb-staff]")).ToHaveCountAsync(1);
        await page.Locator("form[action='/app/onboarding/6']:not(:has(#newName)) button").ClickAsync();

        await Expect(page.Locator("[data-kb-template-service]")).ToHaveCountAsync(3);
        await Expect(page.Locator("[data-kb-template-service='StandardLesson'] input[name$='.Name']")).ToHaveValueAsync("Lesson (1 hour)");
        foreach (var key in new[] { "TrialLesson", "StandardLesson", "ExtendedLesson" })
        {
            await page.Locator($"[data-kb-template-service='{key}'] input[name$='.Price']").FillAsync("40");
        }

        await page.Locator("form[action='/app/onboarding/7'] button[type=submit]").ClickAsync();
        await Expect(page.Locator("[data-kb-rule='bookingRules.cancellationNoticeMinutes']")).ToBeVisibleAsync();
        await Expect(page.Locator("[data-kb-rule='capabilities.Buffers.cleanupMinutes']")).ToHaveCountAsync(0);
        await ContinueAsync(page);
        await page.Locator("form[action='/app/onboarding/9'] button").ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/app$"));

        await Expect(page.Locator("[data-kb-nav='staff']")).ToHaveTextAsync("Instructors");
        await Expect(page.Locator("[data-kb-nav='services']")).ToHaveTextAsync("Lesson types");

        // Lesson types have no buffers in this template.
        await page.Locator("[data-kb-nav='services']").ClickAsync();
        await page.Locator("[data-kb-service='Trial lesson']").ClickAsync();
        await Expect(page.Locator("[data-kb-buffers]")).ToHaveCountAsync(0);

        // The same customer screen, now with an address and students with their own fields.
        await page.Locator("[data-kb-nav='customers']").ClickAsync();
        await page.Locator("[data-kb-new]").ClickAsync();
        await Expect(page.Locator("[data-kb-address]")).ToBeVisibleAsync();
        await Expect(page.Locator("[data-kb-field='Allergies']")).ToHaveCountAsync(0);
        await page.Locator("#Form_DisplayName").FillAsync("Pat Parent");
        await page.Locator("#Form_Address_Line1").FillAsync("4 Station Road");
        await page.Locator("#Form_Address_City").FillAsync("York");
        await page.Locator("[data-kb-customer-form] button[type=submit]").ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/app/customers/\\d+$"));
        await Expect(page.Locator("#Form_Address_Line1")).ToHaveValueAsync("4 Station Road");

        await Expect(page.Locator("[data-kb-recipients] h2")).ToHaveTextAsync("Students");
        await page.Locator("#new_recipient").FillAsync("Sam Learner");
        await page.Locator("#rcpnew_Level").SelectOptionAsync("Beginner");
        await page.Locator("[data-kb-recipient-new] button[type=submit]").ClickAsync();
        await Expect(page.Locator("[data-kb-recipient='Sam Learner']")).ToBeVisibleAsync();
        await Expect(page.Locator("[data-kb-recipient='Sam Learner'] select[name='Fields[Level]']")).ToHaveValueAsync("Beginner");
    }

    [Fact]
    public async Task Management_pages_fit_a_phone_screen_in_french()
    {
        var owner = await TestData.CreateOwnerAsync(app.Services, "Studio Lumière");
        var page = await app.NewPageAsync();
        await page.SetViewportSizeAsync(375, 740);
        await LogInAsync(page, owner.Email);

        await page.Locator("button[aria-label] .bi-translate").ClickAsync();
        await page.Locator("button[lang=fr-FR]").ClickAsync();
        await Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "fr-FR");

        await page.GotoAsync("/app/onboarding/3");
        await page.Locator("#industryId").SelectOptionAsync(new SelectOptionValue { Label = "Moniteurs d'auto-école" });
        await ContinueAsync(page);
        await ContinueAsync(page);
        await AssertFitsAsync(page, "onboarding hours");
        await ContinueAsync(page);
        await page.Locator("form[action='/app/onboarding/6']:not(:has(#newName)) button").ClickAsync();
        await Expect(page.Locator("[data-kb-template-service]")).ToHaveCountAsync(3);
        await AssertFitsAsync(page, "onboarding services");

        var pages = new[] { "/app", "/app/customers", "/app/customers/new", "/app/staff", "/app/staff/new", "/app/services", "/app/services/new", "/app/locations", "/app/locations/new" };
        foreach (var path in pages)
        {
            await page.GotoAsync(path);
            await Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "fr-FR");
            await AssertFitsAsync(page, path);
        }

        await page.GotoAsync("/app/staff");
        await Expect(page.Locator("h1")).ToHaveTextAsync("Enseignants");
        await page.Locator("[data-kb-staff]").First.ClickAsync();
        await AssertFitsAsync(page, "staff details");
        await Expect(page.Locator("[data-kb-week]")).ToContainTextAsync("Lundi");
    }

    private static async Task AssertFitsAsync(IPage page, string what)
    {
        var overflow = await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth - document.documentElement.clientWidth");
        Assert.True(overflow <= 0, $"{what} is {overflow}px wider than the screen.");
    }

    private static async Task ContinueAsync(IPage page)
    {
        var step = await page.Locator("[data-kb-onboarding-step]").GetAttributeAsync("data-kb-onboarding-step");
        await page.Locator($"form[action='/app/onboarding/{step}'] button[type=submit]").Last.ClickAsync();
        await Expect(page.Locator("[data-kb-onboarding-step]")).Not.ToHaveAttributeAsync("data-kb-onboarding-step", step!);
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
