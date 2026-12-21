using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Booker.IntegrationTests;

/// <summary>
/// The public booking page over HTTP: the steps, the review and confirmation, the manage link, and the anti-spam
/// and rate limits that protect it.
/// </summary>
public sealed partial class PublicBookingWebTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_customer_books_and_cancels_through_the_page_in_French()
    {
        var business = await PublicBusinessSetup.CreateAsync(sql.Web.Services, "Hairdressers", Ct);
        using var client = new WebClient(sql.Web);
        client.Http.DefaultRequestHeaders.AcceptLanguage.ParseAdd("fr-FR");

        var (_, details) = await WalkToDetailsAsync(client, business.Slug);
        Assert.Contains("lang=\"fr", details, StringComparison.Ordinal);
        Assert.Contains("Vos coordonnées", details, StringComparison.Ordinal);

        var review = await PostAsync(client, details, $"/book/{business.Slug}/review", new() { ["Details.Name"] = "Camille", ["Details.Email"] = "camille@example.test" });
        Assert.Equal(HttpStatusCode.OK, review.StatusCode);
        var reviewHtml = await review.Content.ReadAsStringAsync(Ct);
        Assert.Contains("data-kb-review", reviewHtml, StringComparison.Ordinal);
        Assert.Contains("Camille", reviewHtml, StringComparison.Ordinal);

        // Without agreeing, nothing is booked.
        var notAgreed = await PostAsync(client, reviewHtml, $"/book/{business.Slug}/confirm", []);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, notAgreed.StatusCode);

        var confirmed = await PostAsync(client, reviewHtml, $"/book/{business.Slug}/confirm", new() { ["Details.Agree"] = "true" });
        Assert.Equal(HttpStatusCode.Redirect, confirmed.StatusCode);
        var manage = confirmed.Headers.Location!.OriginalString;
        Assert.StartsWith($"/book/{business.Slug}/booking/", manage, StringComparison.Ordinal);
        Assert.Contains("booked=true", manage, StringComparison.Ordinal);

        var booked = await client.GetHtmlAsync(manage);
        Assert.Contains("data-kb-booked", booked, StringComparison.Ordinal);
        Assert.Matches(@"data-kb-reference>[A-Z0-9-]+<", booked);

        var cancelled = await PostAsync(client, booked, new Uri(new Uri("http://x"), manage).AbsolutePath + "/cancel", []);
        Assert.Equal(HttpStatusCode.Redirect, cancelled.StatusCode);
        Assert.Contains("data-kb-cancelled", await client.GetHtmlAsync(cancelled.Headers.Location!.OriginalString), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_time_that_has_gone_since_the_review_is_refused_and_the_times_are_shown_again()
    {
        var business = await PublicBusinessSetup.CreateAsync(sql.Web.Services, "Hairdressers", Ct);
        using var client = new WebClient(sql.Web);
        var (_, details) = await WalkToDetailsAsync(client, business.Slug);
        var review = await (await PostAsync(client, details, $"/book/{business.Slug}/review", new() { ["Details.Name"] = "Ash", ["Details.Email"] = "ash@example.test" }))
            .Content.ReadAsStringAsync(Ct);

        // Someone else takes the time first (the business has one member of staff).
        var first = await PostAsync(client, review, $"/book/{business.Slug}/confirm", new() { ["Details.Agree"] = "true", ["Details.Email"] = "other@example.test" });
        Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);

        var second = await PostAsync(client, review, $"/book/{business.Slug}/confirm", new() { ["Details.Agree"] = "true" });
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        var html = await second.Content.ReadAsStringAsync(Ct);
        Assert.Contains("data-kb-step=\"Time\"", html, StringComparison.Ordinal);
        Assert.Contains("data-kb-public-error", html, StringComparison.Ordinal);

        // A price or time sent by the browser is never used: a made-up start time is simply not available.
        var forged = await PostAsync(client, review, $"/book/{business.Slug}/confirm", new() { ["Details.Agree"] = "true", ["Choice.Start"] = "1" });
        Assert.NotEqual(HttpStatusCode.Redirect, forged.StatusCode);
    }

    [Fact]
    public async Task The_honeypot_and_a_form_sent_too_quickly_are_refused()
    {
        var business = await PublicBusinessSetup.CreateAsync(sql.Web.Services, "Hairdressers", Ct);
        using (var client = new WebClient(sql.Web))
        {
            var (_, details) = await WalkToDetailsAsync(client, business.Slug);
            var spam = await PostAsync(client, details, $"/book/{business.Slug}/review",
                new() { ["Details.Name"] = "Bot", ["Details.Email"] = "bot@example.test", ["Details.Website"] = "http://spam.test" });
            Assert.Equal(HttpStatusCode.Redirect, spam.StatusCode);
            Assert.Contains("data-kb-public-error", await client.GetHtmlAsync(spam.Headers.Location!.OriginalString), StringComparison.Ordinal);

            // A forged or missing form ticket is refused too.
            var forged = await PostAsync(client, details, $"/book/{business.Slug}/review",
                new() { ["Details.Name"] = "Bot", ["Details.Email"] = "bot@example.test", ["Details.Issued"] = "forged" });
            Assert.Equal(HttpStatusCode.Redirect, forged.StatusCode);
        }

        using var slow = sql.Web.WithWebHostBuilder(b => b.UseSetting("Booker:PublicBooking:MinimumSecondsToSubmit", "3600"));
        using var http = slow.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        var page = await http.GetStringAsync(new Uri(await DetailsPathAsync(business.Slug), UriKind.Relative), Ct);
        var tooQuick = await PostAsync(http, page, $"/book/{business.Slug}/review", new() { ["Details.Name"] = "Fast", ["Details.Email"] = "fast@example.test" });
        Assert.Equal(HttpStatusCode.Redirect, tooQuick.StatusCode);
    }

    [Fact]
    public async Task The_booking_page_is_rate_limited_per_address()
    {
        var business = await PublicBusinessSetup.CreateAsync(sql.Web.Services, "Hairdressers", Ct);
        using var limited = sql.Web.WithWebHostBuilder(b => b.UseSetting("RateLimiting:PublicBookingReadPermitLimit", "3"));
        using var http = limited.CreateClient();
        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < 5; i++)
        {
            codes.Add((await http.GetAsync(new Uri($"/book/{business.Slug}", UriKind.Relative), Ct)).StatusCode);
        }

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests, HttpStatusCode.TooManyRequests], codes);
    }

    [Fact]
    public async Task Unknown_businesses_and_forged_or_foreign_manage_links_are_not_found()
    {
        var mine = await PublicBusinessSetup.CreateAsync(sql.Web.Services, "Hairdressers", Ct);
        var theirs = await PublicBusinessSetup.CreateAsync(sql.Web.Services, "Hairdressers", Ct);
        using var client = new WebClient(sql.Web);
        Assert.Equal(HttpStatusCode.NotFound, (await client.Http.GetAsync(new Uri("/book/no-such-business-" + Guid.NewGuid().ToString("N")[..8], UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.Http.GetAsync(new Uri($"/book/{mine.Slug}/booking/not-a-token", UriKind.Relative), Ct)).StatusCode);

        var (_, details) = await WalkToDetailsAsync(client, mine.Slug);
        var review = await (await PostAsync(client, details, $"/book/{mine.Slug}/review", new() { ["Details.Name"] = "Jules", ["Details.Email"] = "jules@example.test" }))
            .Content.ReadAsStringAsync(Ct);
        var manage = (await PostAsync(client, review, $"/book/{mine.Slug}/confirm", new() { ["Details.Agree"] = "true" })).Headers.Location!.OriginalString;
        var token = manage.Split('/')[^1].Split('?')[0];

        Assert.Equal(HttpStatusCode.OK, (await client.Http.GetAsync(new Uri($"/book/{mine.Slug}/booking/{token}", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.Http.GetAsync(new Uri($"/book/{theirs.Slug}/booking/{token}", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.Http.GetAsync(new Uri($"/book/{mine.Slug}/booking/{token[..^4]}AAAA", UriKind.Relative), Ct)).StatusCode);
    }

    /// <summary>Follows the first choice (or the last time) on each step, as a customer clicking through would, until the details form.</summary>
    internal static async Task<(string Path, string Html)> WalkToDetailsAsync(WebClient client, string slug)
    {
        var path = $"/book/{slug}";
        for (var i = 0; i < 10; i++)
        {
            var html = await client.GetHtmlAsync(path);
            if (html.Contains("data-kb-step=\"Details\"", StringComparison.Ordinal))
            {
                return (path, html);
            }

            // The latest time offered, clear of the cancellation notice.
            var links = LinkPattern().Matches(html);
            Assert.True(links.Count > 0, "No choice to follow on " + path);
            var link = links[0].Groups["kind"].Value == "time" ? links[^1] : links[0];
            path = WebUtility.HtmlDecode(link.Groups["href"].Value);
        }

        throw new InvalidOperationException("The details step was not reached.");
    }

    private async Task<string> DetailsPathAsync(string slug)
    {
        using var client = new WebClient(sql.Web);
        return (await WalkToDetailsAsync(client, slug)).Path;
    }

    internal static Task<HttpResponseMessage> PostAsync(WebClient client, string html, string action, Dictionary<string, string> changes) =>
        PostAsync(client.Http, html, action, changes);

    /// <summary>Posts the form with <paramref name="action"/> on the page, as a browser would, with some fields changed.</summary>
    private static async Task<HttpResponseMessage> PostAsync(HttpClient http, string html, string action, Dictionary<string, string> changes)
    {
        var form = Regex.Match(html, "<form[^>]*action=\"" + Regex.Escape(action) + "\"[^>]*>(?<body>[\\s\\S]*?)</form>");
        Assert.True(form.Success, "No form for " + action);
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match input in InputPattern().Matches(form.Groups["body"].Value))
        {
            var tag = input.Value;
            var name = Attribute(tag, "name");
            if (name is null || Attribute(tag, "type") == "checkbox")
            {
                continue;
            }

            fields[name] = WebUtility.HtmlDecode(Attribute(tag, "value") ?? string.Empty);
        }

        foreach (var (name, value) in changes)
        {
            fields[name] = value;
        }

        using var content = new FormUrlEncodedContent(fields);
        return await http.PostAsync(new Uri(action, UriKind.Relative), content);
    }

    private static string? Attribute(string tag, string name)
    {
        var match = Regex.Match(tag, "\\s" + name + "=\"(?<v>[^\"]*)\"");
        return match.Success ? match.Groups["v"].Value : null;
    }

    [GeneratedRegex("<a [^>]*href=\"(?<href>[^\"]+)\"[^>]*data-kb-(?<kind>option|time)")]
    private static partial Regex LinkPattern();

    [GeneratedRegex("<input\\b[^>]*>")]
    private static partial Regex InputPattern();
}
