using System.Net;
using System.Text.Json;
using Booker.Application.Notifications;
using Booker.Application.Sms;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>Phase 12: the SMS messaging settings page, its live preview, the dashboard low-balance warning and permissions.</summary>
public sealed class SmsSettingsWebTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Page = "/app/sms/settings";

    private async Task<(TestOwner Owner, WebClient Client)> SignedInAsync(string name)
    {
        var owner = await TestData.CreateOwnerAsync(sql.Web.Services, name, planCode: null);
        var client = new WebClient(sql.Web);
        await client.LoginAsync(owner.Email, owner.Password);
        return (owner, client);
    }

    private async Task<SmsSettings> SettingsAsync(int tenantId)
    {
        await using var scope = sql.Web.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<SmsSettingsService>().GetAsync(tenantId, Ct);
    }

    private static async Task<string> PostAsync(WebClient client, string action, Dictionary<string, string> fields)
    {
        using var response = await client.PostFormAsync(Page, action, fields);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith(Page, response.Headers.Location!.OriginalString, StringComparison.Ordinal);
        return await client.GetHtmlAsync(Page);
    }

    [Fact]
    public async Task The_owner_switches_messages_on_and_sets_reminders_wording_and_thresholds()
    {
        var (owner, client) = await SignedInAsync("Sms Settings Page");
        using var _ = client;

        var page = await client.GetHtmlAsync(Page);
        Assert.Contains("data-kb-nav=\"sms-settings\"", page, StringComparison.Ordinal);
        Assert.Contains("data-kb-sms-rule=\"1440\"", page, StringComparison.Ordinal);
        Assert.Contains("data-kb-sms-rule=\"120\"", page, StringComparison.Ordinal);
        Assert.Contains("data-kb-sms-template=\"Reminder\" data-kb-sms-culture=\"fr-FR\"", page, StringComparison.Ordinal);
        Assert.DoesNotContain("checked=\"checked\" data-kb-sms-kind", page, StringComparison.Ordinal); // everything off at first
        Assert.Contains("data-kb-sms-auto=\"off\"", page, StringComparison.Ordinal);

        await PostAsync(client, Page, new() { ["reminders"] = "true", ["confirmations"] = "true", ["senderId"] = "Studio K" });
        var saved = await SettingsAsync(owner.TenantId);
        Assert.True(saved.RemindersEnabled);
        Assert.True(saved.ConfirmationsEnabled);
        Assert.False(saved.CancellationsEnabled);
        Assert.Equal("Studio K", saved.SenderId);

        // A sender id that carriers refuse is not saved; the page says why.
        await PostAsync(client, Page, new() { ["reminders"] = "true", ["senderId"] = "01234567" });
        Assert.Equal("Studio K", (await SettingsAsync(owner.TenantId)).SenderId);

        await PostAsync(client, Page + "/reminders", new() { ["hours"] = "0.5" });
        var rules = (await SettingsAsync(owner.TenantId)).Rules;
        Assert.Equal([30, 120, 1440], rules.Select(r => r.LeadMinutes).Order());
        await PostAsync(client, Page + $"/reminders/{rules.Single(r => r.LeadMinutes == 1440).Id}/remove", []);
        Assert.Equal([30, 120], (await SettingsAsync(owner.TenantId)).Rules.Select(r => r.LeadMinutes).Order());

        await PostAsync(client, Page + "/thresholds", new() { ["thresholds"] = "30, 5" });
        Assert.Equal([30, 5], (await SettingsAsync(owner.TenantId)).Thresholds.Select(t => t.Threshold).OrderDescending());

        var custom = "Hi {CustomerFirstName}, see you {Date} at {Time}. {BusinessName}";
        var withTemplate = await PostAsync(client, Page + "/templates", new() { ["kind"] = "Reminder", ["culture"] = "en-GB", ["body"] = custom });
        Assert.Contains("data-kb-sms-custom", withTemplate, StringComparison.Ordinal);
        Assert.Contains("Hi Alex, see you", withTemplate, StringComparison.Ordinal);
        await PostAsync(client, Page + "/templates", new() { ["kind"] = "Reminder", ["culture"] = "en-GB", ["body"] = custom, ["reset"] = "true" });
        Assert.DoesNotContain("data-kb-sms-custom", await client.GetHtmlAsync(Page), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_preview_counts_characters_encoding_segments_and_credits()
    {
        var (_, client) = await SignedInAsync("Sms Preview Page");
        using var __ = client;
        var token = await client.GetMetaTokenAsync(Page);

        async Task<JsonElement> PreviewAsync(string template, string culture)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(Page + "/preview", UriKind.Relative))
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["template"] = template, ["culture"] = culture }),
            };
            request.Headers.Add("RequestVerificationToken", token);
            using var response = await client.Http.SendAsync(request, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct)).RootElement.Clone();
        }

        var plain = await PreviewAsync("Reminder from {BusinessName}", "en-GB");
        Assert.Equal("Reminder from Sms Preview Page", plain.GetProperty("text").GetString());
        Assert.Equal("Gsm7", plain.GetProperty("encoding").GetString());
        Assert.Equal(1, plain.GetProperty("credits").GetInt32());

        var french = await PreviewAsync("À bientôt ! " + new string('x', 70), "fr-FR");
        Assert.Equal("Ucs2", french.GetProperty("encoding").GetString());
        Assert.Equal(2, french.GetProperty("segments").GetInt32());
        Assert.Contains("ô", french.GetProperty("nonGsm").EnumerateArray().Select(e => e.GetString()));
        Assert.Contains("2", french.GetProperty("summary").GetString(), StringComparison.Ordinal);

        // Without the antiforgery token the request is refused.
        using var anonymous = await client.Http.PostAsync(new Uri(Page + "/preview", UriKind.Relative),
            new FormUrlEncodedContent(new Dictionary<string, string> { ["template"] = "x" }), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, anonymous.StatusCode);
    }

    [Fact]
    public async Task The_dashboard_warns_about_a_low_balance_once_SMS_is_switched_on()
    {
        var (owner, client) = await SignedInAsync("Sms Dashboard Warning");
        using var _ = client;
        Assert.DoesNotContain("data-kb-sms-low-balance", await client.GetHtmlAsync("/app"), StringComparison.Ordinal); // not using SMS yet

        await PostAsync(client, Page, new() { ["reminders"] = "true" });
        var warned = await client.GetHtmlAsync("/app");
        Assert.Contains("data-kb-sms-low-balance=\"0\"", warned, StringComparison.Ordinal);
        Assert.Contains("data-kb-sms-low-buy", warned, StringComparison.Ordinal);

        await using (var scope = sql.Web.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<SmsWalletService>()
                .AdjustAsync(owner.TenantId, 500, "Test credits", owner.UserId, "seed-" + Guid.NewGuid().ToString("N"), Ct);
        }

        Assert.DoesNotContain("data-kb-sms-low-balance", await client.GetHtmlAsync("/app"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Automatic_top_up_starts_with_saving_a_card_through_Stripe()
    {
        var (owner, client) = await SignedInAsync("Sms Card Page");
        using var _ = client;
        var page = await client.GetHtmlAsync(Page);
        Assert.Contains("data-kb-sms-card=\"none\"", page, StringComparison.Ordinal);
        Assert.DoesNotContain("data-kb-sms-auto-enabled", page, StringComparison.Ordinal); // no card, nothing to switch on

        using var started = await client.PostFormAsync(Page, Page + "/card", new Dictionary<string, string>());
        Assert.Equal(HttpStatusCode.Redirect, started.StatusCode);
        Assert.Equal("checkout.stripe.com", started.Headers.Location!.Host);

        var kit = new StripeTestKit(sql);
        var session = kit.Stripe.SetupSessionFor(owner.TenantId);
        kit.Stripe.CompleteSetup(session);
        await kit.DeliverAsync(Booker.Application.Payments.StripeEndpoint.Platform, FakeStripe.Event("checkout.session.completed", "checkout.session", session));
        var withCard = await client.GetHtmlAsync(Page + "?card=saved");
        Assert.Contains("data-kb-sms-card=\"saved\"", withCard, StringComparison.Ordinal);

        // Switching on without ticking the authorisation is refused.
        await PostAsync(client, Page + "/auto-top-up", new() { ["enabled"] = "true", ["threshold"] = "20", ["package"] = "Sms100", ["monthlyLimit"] = "50", ["maxPerMonth"] = "2" });
        Assert.False((await SettingsAsync(owner.TenantId)).AutoTopUpEnabled);
        await PostAsync(client, Page + "/auto-top-up", new()
        {
            ["enabled"] = "true", ["threshold"] = "20", ["package"] = "Sms100", ["monthlyLimit"] = "50", ["maxPerMonth"] = "2", ["notify"] = "true", ["consent"] = "true",
        });
        Assert.True((await SettingsAsync(owner.TenantId)).AutoTopUpEnabled);
        Assert.Contains("data-kb-sms-auto=\"on\"", await client.GetHtmlAsync(Page), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Signed_out_visitors_cannot_open_the_settings()
    {
        var anonymous = sql.Web.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var response = await anonymous.GetAsync(new Uri(Page, UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/login", response.Headers.Location!.OriginalString, StringComparison.Ordinal);
    }
}
