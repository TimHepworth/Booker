using System.Net;
using System.Text.RegularExpressions;
using Booker.Infrastructure.Email;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>
/// Phase 1 acceptance criteria (spec §45) through the real web app and database:
/// register, create a business, log in, switch language, switch theme, and isolate two businesses.
/// </summary>
public sealed partial class Phase1AcceptanceTests(SqlServerFixture sql)
{
    private BookerWebFactory Web => sql.Web;

    [Fact]
    public async Task Owner_registers_confirms_email_logs_in_and_sees_their_business()
    {
        using var client = new WebClient(Web);
        var email = TestData.NewEmail();

        var registered = await RegisterAsync(client, email, "Maple Physiotherapy");
        Assert.Equal(HttpStatusCode.Redirect, registered.StatusCode);
        Assert.Equal("/account/check-email", registered.Headers.Location!.OriginalString);

        // Unconfirmed accounts cannot sign in.
        var early = await client.LoginAsync(email, TestData.Password);
        Assert.Equal(HttpStatusCode.OK, early.StatusCode);

        await ConfirmEmailAsync(client, email);

        var login = await client.LoginAsync(email, TestData.Password);
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.Equal("/app", login.Headers.Location!.OriginalString);

        var dashboard = await client.GetHtmlAsync("/app");
        Assert.Contains("Maple Physiotherapy", dashboard, StringComparison.Ordinal);

        var settings = await client.GetHtmlAsync("/app/settings");
        Assert.Contains("Maple Physiotherapy", settings, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Signed_in_user_switches_language_and_it_is_remembered()
    {
        var owner = await TestData.CreateOwnerAsync(Web.Services, "Language Studio");
        using var client = new WebClient(Web);
        Assert.Equal(HttpStatusCode.Redirect, (await client.LoginAsync(owner.Email, owner.Password)).StatusCode);
        Assert.Contains("lang=\"en-GB\"", await client.GetHtmlAsync("/app"), StringComparison.Ordinal);

        var switched = await client.PostFormAsync("/app", "/preferences/culture",
            new Dictionary<string, string> { ["culture"] = "fr-FR", ["returnUrl"] = "/app" });
        Assert.Equal(HttpStatusCode.Redirect, switched.StatusCode);
        Assert.Contains("lang=\"fr-FR\"", await client.GetHtmlAsync("/app"), StringComparison.Ordinal);

        // A new browser (no culture cookie, English browser language) still gets French from the saved preference.
        using var other = new WebClient(Web);
        other.Http.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en-GB");
        Assert.Equal(HttpStatusCode.Redirect, (await other.LoginAsync(owner.Email, owner.Password)).StatusCode);
        Assert.Contains("lang=\"fr-FR\"", await other.GetHtmlAsync("/app"), StringComparison.Ordinal);

        var unsupported = await client.PostFormAsync("/app", "/preferences/culture",
            new Dictionary<string, string> { ["culture"] = "de-DE", ["returnUrl"] = "/app" });
        Assert.Equal(HttpStatusCode.BadRequest, unsupported.StatusCode);
    }

    [Fact]
    public async Task Signed_in_user_switches_theme_and_it_is_remembered()
    {
        var owner = await TestData.CreateOwnerAsync(Web.Services, "Theme Studio");
        using var client = new WebClient(Web);
        Assert.Equal(HttpStatusCode.Redirect, (await client.LoginAsync(owner.Email, owner.Password)).StatusCode);
        Assert.Contains("data-theme-pref=\"System\"", await client.GetHtmlAsync("/app"), StringComparison.Ordinal);

        var token = await client.GetMetaTokenAsync("/app");
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/preferences/theme", UriKind.Relative))
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["theme"] = "Dark" }),
        };
        request.Headers.Add("RequestVerificationToken", token);
        var response = await client.Http.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        Assert.Contains("data-theme-pref=\"Dark\"", await client.GetHtmlAsync("/app"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Two_businesses_are_isolated_in_the_web_app()
    {
        var alice = await TestData.CreateOwnerAsync(Web.Services, "Alice Hair");
        var bob = await TestData.CreateOwnerAsync(Web.Services, "Bob Motors");
        using var client = new WebClient(Web);
        Assert.Equal(HttpStatusCode.Redirect, (await client.LoginAsync(alice.Email, alice.Password)).StatusCode);

        var businesses = await client.GetHtmlAsync("/app/businesses");
        Assert.Contains("Alice Hair", businesses, StringComparison.Ordinal);
        Assert.DoesNotContain("Bob Motors", businesses, StringComparison.Ordinal);

        // Posting another owner's business id is refused.
        var hijack = await client.PostFormAsync("/app", "/app/switch-business",
            new Dictionary<string, string> { ["tenantId"] = bob.TenantId.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        Assert.Equal(HttpStatusCode.Redirect, hijack.StatusCode);
        Assert.StartsWith("/access-denied", hijack.Headers.Location!.PathAndQueryOrOriginal(), StringComparison.Ordinal);

        var dashboard = await client.GetHtmlAsync("/app");
        Assert.Contains("Alice Hair", dashboard, StringComparison.Ordinal);
        Assert.DoesNotContain("Bob Motors", dashboard, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Owner_can_create_a_second_business_and_switch_between_them()
    {
        var owner = await TestData.CreateOwnerAsync(Web.Services, "First Bistro");
        using var client = new WebClient(Web);
        Assert.Equal(HttpStatusCode.Redirect, (await client.LoginAsync(owner.Email, owner.Password)).StatusCode);

        var created = await client.PostFormAsync("/app/businesses/new", "/app/businesses/new", new Dictionary<string, string>
        {
            ["BusinessName"] = "Second Bistro",
            ["TimeZoneId"] = "Europe/Paris",
            ["CurrencyCode"] = "EUR",
        });
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        Assert.Contains("Second Bistro", await client.GetHtmlAsync("/app"), StringComparison.Ordinal);

        var back = await client.PostFormAsync("/app", "/app/switch-business",
            new Dictionary<string, string> { ["tenantId"] = owner.TenantId.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        Assert.Equal(HttpStatusCode.Redirect, back.StatusCode);
        Assert.Contains("First Bistro", await client.GetHtmlAsync("/app"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Anonymous_visitors_are_sent_to_login()
    {
        using var client = new WebClient(Web);
        var response = await client.Http.GetAsync(new Uri("/app", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/login", response.Headers.Location!.OriginalString, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Posts_without_an_antiforgery_token_are_rejected()
    {
        using var client = new WebClient(Web);
        using var content = new FormUrlEncodedContent(new Dictionary<string, string> { ["Email"] = "x@example.test", ["Password"] = "whatever" });
        var response = await client.Http.PostAsync(new Uri("/login", UriKind.Relative), content, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Repeated_wrong_passwords_lock_the_account()
    {
        var owner = await TestData.CreateOwnerAsync(Web.Services, "Lockout Studio");
        using var client = new WebClient(Web);
        HttpResponseMessage? last = null;
        for (var i = 0; i < 5; i++)
        {
            last = await client.LoginAsync(owner.Email, "Wrong-Password-1");
        }

        Assert.Equal(HttpStatusCode.Redirect, last!.StatusCode);
        Assert.Equal("/account/lockout", last.Headers.Location!.OriginalString);

        // Even the right password is refused while locked out.
        var correct = await client.LoginAsync(owner.Email, owner.Password);
        Assert.Equal("/account/lockout", correct.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Pages_carry_security_headers()
    {
        using var client = new WebClient(Web);
        var response = await client.Http.GetAsync(new Uri("/", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.True(response.Headers.Contains("Content-Security-Policy"));
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
    }

    private static Task<HttpResponseMessage> RegisterAsync(WebClient client, string email, string businessName) =>
        client.PostFormAsync("/register", "/register", new Dictionary<string, string>
        {
            ["DisplayName"] = "Sam Owner",
            ["Email"] = email,
            ["Password"] = TestData.Password,
            ["ConfirmPassword"] = TestData.Password,
            ["BusinessName"] = businessName,
            ["TimeZoneId"] = "Europe/London",
            ["CurrencyCode"] = "GBP",
            ["AcceptTerms"] = "true",
        });

    private async Task ConfirmEmailAsync(WebClient client, string email)
    {
        var mailbox = Web.Services.GetRequiredService<DevelopmentMailbox>();
        var message = Assert.Single(mailbox.ListFor(email));
        var link = ConfirmLink().Match(message.Message.TextBody);
        Assert.True(link.Success, "No confirmation link in the email.");

        var html = await client.GetHtmlAsync(new Uri(link.Value).PathAndQuery);
        Assert.Contains("data-kb-confirmed=\"true\"", html, StringComparison.Ordinal);
    }

    [GeneratedRegex(@"https?://\S+/account/confirm-email\?\S+")]
    private static partial Regex ConfirmLink();
}

internal static class UriExtensions
{
    public static string PathAndQueryOrOriginal(this Uri uri) => uri.IsAbsoluteUri ? uri.PathAndQuery : uri.OriginalString;
}
