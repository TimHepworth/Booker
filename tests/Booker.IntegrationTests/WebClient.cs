using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Booker.IntegrationTests;

/// <summary>A browser-like client: keeps cookies, does not follow redirects, and posts forms with their antiforgery token.</summary>
internal sealed partial class WebClient(BookerWebFactory factory) : IDisposable
{
    public HttpClient Http { get; } = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    public async Task<string> GetHtmlAsync(string path)
    {
        var response = await Http.GetAsync(new Uri(path, UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }

    /// <summary>Loads <paramref name="formPage"/>, takes its antiforgery token and posts the fields to <paramref name="action"/>.</summary>
    public async Task<HttpResponseMessage> PostFormAsync(string formPage, string action, IDictionary<string, string> fields)
    {
        var token = await GetFormTokenAsync(formPage);
        var body = new Dictionary<string, string>(fields) { ["__RequestVerificationToken"] = token };
        using var content = new FormUrlEncodedContent(body);
        return await Http.PostAsync(new Uri(action, UriKind.Relative), content);
    }

    /// <summary>The hidden form field a browser would submit.</summary>
    public async Task<string> GetFormTokenAsync(string page) => Extract(await GetHtmlAsync(page), FormTokenPattern(), page);

    /// <summary>The meta tag token that scripts send in the RequestVerificationToken header.</summary>
    public async Task<string> GetMetaTokenAsync(string page) => Extract(await GetHtmlAsync(page), MetaTokenPattern(), page);

    private static string Extract(string html, Regex pattern, string page)
    {
        var match = pattern.Match(html);
        Assert.True(match.Success, $"No antiforgery token on {page}.");
        return WebUtility.HtmlDecode(match.Groups["token"].Value);
    }

    public Task<HttpResponseMessage> LoginAsync(string email, string password) =>
        PostFormAsync("/login", "/login", new Dictionary<string, string> { ["Email"] = email, ["Password"] = password });

    public void Dispose() => Http.Dispose();

    [GeneratedRegex("""<input name="__RequestVerificationToken" type="hidden" value="(?<token>[^"]+)""")]
    private static partial Regex FormTokenPattern();

    [GeneratedRegex("""<meta name="request-verification-token" content="(?<token>[^"]+)""")]
    private static partial Regex MetaTokenPattern();
}
