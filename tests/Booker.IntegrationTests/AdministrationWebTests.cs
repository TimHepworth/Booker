using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Booker.Application.Administration;
using Booker.Application.Entitlements;
using Booker.Application.Sms;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>
/// Phase 13: the platform administration area (spec §32). Only platform administrators get in; plans, entitlements,
/// prices, SMS packages and templates change without code changes; every change is audited.
/// </summary>
public sealed class AdministrationWebTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IServiceProvider Services => sql.Web.Services;

    private StripeTestKit Kit => new(sql);

    /// <summary>A registered user made a platform administrator (as the migrator's --grant-platform-admin does), signed in.</summary>
    private async Task<(TestOwner Admin, WebClient Client)> AdminAsync(string name)
    {
        var admin = await TestData.CreateOwnerAsync(Services, name, planCode: null);
        using (var scope = Services.CreateScope())
        {
            var repository = scope.ServiceProvider.GetRequiredService<IAdministrationRepository>();
            Assert.True(await repository.GrantPlatformAdministratorAsync(admin.Email.ToUpperInvariant(), Ct));
            Assert.False(await repository.GrantPlatformAdministratorAsync(admin.Email.ToUpperInvariant(), Ct));
        }

        var client = new WebClient(sql.Web);
        await client.LoginAsync(admin.Email, TestData.Password);
        return (admin, client);
    }

    private async Task<int> AuditCountAsync(string action, string entityId) =>
        await Kit.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.KB_AuditLogs WHERE Action = @p0 AND EntityId = @p1 AND ActorKind = 'PlatformAdmin'", action, entityId);

    private static async Task<string> PostAsync(WebClient client, string formPage, string action, Dictionary<string, string> fields)
    {
        using var response = await client.PostFormAsync(formPage, action, fields);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.OriginalString;
        return await client.GetHtmlAsync(location.Split('#')[0]);
    }

    [Fact]
    public async Task Only_platform_administrators_can_open_the_administration_area()
    {
        using var anonymous = new WebClient(sql.Web);
        using var anonymousResponse = await anonymous.Http.GetAsync(new Uri("/admin", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.Redirect, anonymousResponse.StatusCode);
        Assert.Contains("/login", anonymousResponse.Headers.Location!.OriginalString, StringComparison.Ordinal);

        var owner = await TestData.CreateOwnerAsync(Services, "Admin Outsider");
        using var client = new WebClient(sql.Web);
        await client.LoginAsync(owner.Email, TestData.Password);
        foreach (var path in new[] { "/admin", "/admin/businesses", $"/admin/businesses/{owner.TenantId}", "/admin/plans", "/admin/sms-pricing", "/admin/templates", "/admin/logs" })
        {
            using var response = await client.Http.GetAsync(new Uri(path, UriKind.Relative), Ct);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Contains("/access-denied", response.Headers.Location!.OriginalString, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("data-kb-admin-link", await client.GetHtmlAsync("/app"), StringComparison.Ordinal);

        // A change posted directly is refused too, and nothing is written.
        var token = await client.GetFormTokenAsync("/app");
        using var content = new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token, ["credits"] = "500", ["reason"] = "x", ["requestKey"] = "abc" });
        using var post = await client.Http.PostAsync(new Uri($"/admin/businesses/{owner.TenantId}/sms-adjust", UriKind.Relative), content, Ct);
        Assert.Equal(HttpStatusCode.Redirect, post.StatusCode);
        Assert.Contains("/access-denied", post.Headers.Location!.OriginalString, StringComparison.Ordinal);
        using var scope = Services.CreateScope();
        Assert.Equal(0, (await scope.ServiceProvider.GetRequiredService<SmsWalletService>().GetBalanceAsync(owner.TenantId, Ct)).AvailableCredits);
    }

    [Fact]
    public async Task An_administrator_reviews_a_business_corrects_its_sms_credits_and_gives_it_an_exception()
    {
        var (_, client) = await AdminAsync("Admin Support");
        using var _ = client;
        var business = await TestData.CreateOwnerAsync(Services, "Admin Target Bakery", planCode: null);

        Assert.Contains("data-kb-admin-link", await client.GetHtmlAsync("/app"), StringComparison.Ordinal);
        var overview = await client.GetHtmlAsync("/admin");
        Assert.Contains("data-kb-admin-stats", overview, StringComparison.Ordinal);
        Assert.Contains("data-kb-plan-count=\"Free\"", overview, StringComparison.Ordinal);

        var list = await client.GetHtmlAsync("/admin/businesses?q=Target%20Bakery");
        Assert.Contains($"data-kb-admin-business=\"{business.Slug}\"", list, StringComparison.Ordinal);
        Assert.Contains(business.Email, list, StringComparison.Ordinal);
        Assert.DoesNotContain("data-kb-admin-business=\"" + "admin-support", list, StringComparison.Ordinal);

        var page = $"/admin/businesses/{business.TenantId}";
        var details = await client.GetHtmlAsync(page);
        Assert.Contains("data-kb-admin-plan=\"Free\"", details, StringComparison.Ordinal);
        Assert.Contains("data-kb-admin-usage=\"MaximumStaff\"", details, StringComparison.Ordinal);

        // A correction needs a reason; with one it goes to the ledger and the audit log, once per form.
        var key = System.Text.RegularExpressions.Regex.Match(details, "name=\"requestKey\" value=\"(?<k>[^\"]+)\"").Groups["k"].Value;
        var refused = await PostAsync(client, page, page + "/sms-adjust", new() { ["credits"] = "250", ["reason"] = " ", ["requestKey"] = key });
        Assert.Contains("data-kb-admin-error", refused, StringComparison.Ordinal);
        await PostAsync(client, page, page + "/sms-adjust", new() { ["credits"] = "250", ["reason"] = "Goodwill after outage", ["requestKey"] = key });
        var again = await PostAsync(client, page, page + "/sms-adjust", new() { ["credits"] = "250", ["reason"] = "Goodwill after outage", ["requestKey"] = key });
        Assert.Contains("data-kb-admin-sms-available>250<", again, StringComparison.Ordinal);
        Assert.Equal(1, await Kit.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.KB_SmsCreditTransactions WHERE TenantId = @p0 AND Kind = 'AdminAdjustment'", business.TenantId));

        // An exception to the plan: three staff instead of one, with a reason.
        var withOverride = await PostAsync(client, page, page + "/overrides", new() { ["featureKey"] = "MaximumStaff", ["limit"] = "3", ["reason"] = "Pilot customer" });
        Assert.Contains("data-kb-admin-override=\"MaximumStaff\"", withOverride, StringComparison.Ordinal);
        using (var scope = Services.CreateScope())
        {
            var entitlements = scope.ServiceProvider.GetRequiredService<ISubscriptionEntitlementService>();
            Assert.Equal(3, (await entitlements.GetAsync(business.TenantId, Ct)).Limit("MaximumStaff"));
        }

        var removed = await PostAsync(client, page, page + "/overrides/remove", new() { ["featureKey"] = "MaximumStaff" });
        Assert.DoesNotContain("data-kb-admin-override=\"MaximumStaff\"", removed, StringComparison.Ordinal);

        var logs = await client.GetHtmlAsync($"/admin/logs?business={business.TenantId}");
        Assert.Contains("data-kb-audit-action=\"Entitlement.OverrideSaved\"", logs, StringComparison.Ordinal);
        Assert.Contains("data-kb-audit-action=\"Entitlement.OverrideRemoved\"", logs, StringComparison.Ordinal);
        Assert.Contains("Sms.", logs, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Plan_entitlements_and_prices_change_without_code_and_are_audited()
    {
        var (_, client) = await AdminAsync("Admin Pricing");
        using var _ = client;
        var standard = await TestData.CreateOwnerAsync(Services, "Admin Standard Shop", planCode: "Standard");
        var plans = await client.GetHtmlAsync("/admin/plans");
        Assert.Contains("data-kb-feature-form=\"Standard:ApiAccess\"", plans, StringComparison.Ordinal);

        bool ApiAccess(EntitlementSet set) => set.IsEnabled("ApiAccess");
        using (var scope = Services.CreateScope())
        {
            Assert.False(ApiAccess(await scope.ServiceProvider.GetRequiredService<ISubscriptionEntitlementService>().GetAsync(standard.TenantId, Ct)));
        }

        try
        {
            await PostAsync(client, "/admin/plans", "/admin/plans/Standard/features/ApiAccess", new() { ["enabled"] = "true" });
            using (var scope = Services.CreateScope())
            {
                // The cached entitlements were dropped: the business sees the new value at once on this server.
                Assert.True(ApiAccess(await scope.ServiceProvider.GetRequiredService<ISubscriptionEntitlementService>().GetAsync(standard.TenantId, Ct)));
            }

            Assert.True(await AuditCountAsync("SubscriptionPlan.FeatureSaved", "Standard") >= 1);
        }
        finally
        {
            await PostAsync(client, "/admin/plans", "/admin/plans/Standard/features/ApiAccess", new() { ["enabled"] = "false" });
        }

        // A limit of the wrong kind is refused with a message.
        var wrong = await PostAsync(client, "/admin/plans", "/admin/plans/Standard/features/ApiAccess", new() { ["limit"] = "4" });
        Assert.Contains("data-kb-admin-error", wrong, StringComparison.Ordinal);

        // The plan for new businesses cannot be left without one.
        var noDefault = await PostAsync(client, "/admin/plans", "/admin/plans/Free", new() { ["sortOrder"] = "10", ["isPublic"] = "true" });
        Assert.Contains("data-kb-admin-error", noDefault, StringComparison.Ordinal);

        // A new list price (in euros, which these tests do not sell) keeps the old one for existing subscribers.
        var stripePrice = "price_admin" + Guid.NewGuid().ToString("N")[..10];
        var bad = await PostAsync(client, "/admin/plans", "/admin/plans/prices", new() { ["Plan"] = "Professional", ["Currency"] = "EUR", ["Interval"] = "Year", ["Amount"] = "149.00", ["StripePriceId"] = "not-a-price" });
        Assert.Contains("data-kb-admin-error", bad, StringComparison.Ordinal);
        // Euros have no price yet: the first one is added, then a price change keeps it, as legacy, for its subscribers.
        var firstPrice = "price_admin" + Guid.NewGuid().ToString("N")[..10];
        await PostAsync(client, "/admin/plans", "/admin/plans/prices", new() { ["Plan"] = "Professional", ["Currency"] = "EUR", ["Interval"] = "Year", ["Amount"] = "139.00", ["StripePriceId"] = firstPrice });
        var priced = await PostAsync(client, "/admin/plans", "/admin/plans/prices", new() { ["Plan"] = "Professional", ["Currency"] = "EUR", ["Interval"] = "Year", ["Amount"] = "149.00", ["StripePriceId"] = stripePrice });
        Assert.Contains(stripePrice, priced, StringComparison.Ordinal);
        Assert.Equal(149.00m, await Kit.ScalarAsync<decimal>("SELECT Amount FROM dbo.KB_SubscriptionPlanPrices WHERE StripePriceId = @p0 AND IsActive = 1", stripePrice));
        Assert.True(await Kit.ScalarAsync<bool>("SELECT IsLegacy FROM dbo.KB_SubscriptionPlanPrices WHERE StripePriceId = @p0 AND IsActive = 0", firstPrice));
        var duplicate = await PostAsync(client, "/admin/plans", "/admin/plans/prices", new() { ["Plan"] = "Standard", ["Currency"] = "EUR", ["Interval"] = "Year", ["Amount"] = "1.00", ["StripePriceId"] = stripePrice });
        Assert.Contains("data-kb-admin-error", duplicate, StringComparison.Ordinal);
        Assert.Equal(1, await Kit.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.KB_AuditLogs WHERE Action = 'SubscriptionPlan.PriceAdded' AND DetailsJson LIKE '%' + @p0 + '%'", stripePrice));

        // Start-up configuration never replaces a price an administrator set.
        using (var scope = Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<Booker.Application.Payments.IPaymentRepository>()
                .SetPlanPriceStripeIdsAsync("Professional", "EUR", "Year", "price_from_config_" + Guid.NewGuid().ToString("N")[..6], null, Ct);
        }

        Assert.Equal(stripePrice, await Kit.ScalarAsync<string>("SELECT p.StripePriceId FROM dbo.KB_SubscriptionPlanPrices p JOIN dbo.KB_SubscriptionPlans s ON s.PlanId = p.PlanId WHERE s.Code = 'Professional' AND p.CurrencyCode = 'EUR' AND p.BillingInterval = 'Year' AND p.IsActive = 1"));
    }

    [Fact]
    public async Task Sms_packages_and_their_prices_are_managed_without_code()
    {
        var (_, client) = await AdminAsync("Admin Sms");
        using var _ = client;
        var code = "t" + Guid.NewGuid().ToString("N")[..8];
        var stripePrice = "price_sms" + Guid.NewGuid().ToString("N")[..10];

        var created = await PostAsync(client, "/admin/sms-pricing", "/admin/sms-pricing/packages", new() { ["code"] = code, ["credits"] = "750", ["sortOrder"] = "900" });
        Assert.Contains($"data-kb-admin-package=\"{code}\"", created, StringComparison.Ordinal);
        await PostAsync(client, "/admin/sms-pricing", "/admin/sms-pricing/prices", new() { ["Package"] = code, ["Currency"] = "EUR", ["Amount"] = "42.50", ["StripePriceId"] = stripePrice });

        using (var scope = Services.CreateScope())
        {
            var packages = scope.ServiceProvider.GetRequiredService<ISmsWalletRepository>();
            Assert.DoesNotContain(await packages.ListPackagesAsync("EUR", Ct), p => p.Code == code); // new packages start hidden
        }

        try
        {
            var shown = await PostAsync(client, "/admin/sms-pricing", "/admin/sms-pricing/packages",
                new() { ["code"] = code, ["credits"] = "750", ["sortOrder"] = "900", ["isVisible"] = "true", ["isAvailable"] = "true" });
            Assert.Contains($"data-kb-package-price=\"{code}:EUR\"", shown, StringComparison.Ordinal);
            using var scope = Services.CreateScope();
            var offer = (await scope.ServiceProvider.GetRequiredService<ISmsWalletRepository>().ListPackagesAsync("EUR", Ct)).Single(p => p.Code == code);
            Assert.Equal((750, 42.50m), (offer.Credits, offer.Amount));
        }
        finally
        {
            await PostAsync(client, "/admin/sms-pricing", "/admin/sms-pricing/packages", new() { ["code"] = code, ["credits"] = "750", ["sortOrder"] = "900" });
        }

        Assert.Equal(1, await AuditCountAsync("SmsPackage.Created", code));
        Assert.Equal(2, await AuditCountAsync("SmsPackage.Updated", code));
        Assert.Equal(1, await AuditCountAsync("SmsPackage.PriceAdded", code));

        var invalid = await PostAsync(client, "/admin/sms-pricing", "/admin/sms-pricing/packages", new() { ["code"] = "Bad Code!", ["credits"] = "0" });
        Assert.Contains("data-kb-admin-error", invalid, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_template_file_is_uploaded_as_a_draft_published_and_retired()
    {
        var (_, client) = await AdminAsync("Admin Templates");
        using var _ = client;
        var json = TemplateStorageTests.NewTemplate(out var code);

        var token = await client.GetFormTokenAsync("/admin/templates");
        using (var form = new MultipartFormDataContent())
        {
            form.Add(new StringContent(token), "__RequestVerificationToken");
            var file = new ByteArrayContent(Encoding.UTF8.GetBytes(json));
            file.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            form.Add(file, "file", "template.json");
            using var response = await client.Http.PostAsync(new Uri("/admin/templates/import", UriKind.Relative), form, Ct);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        }

        var page = await client.GetHtmlAsync("/admin/templates");
        Assert.Contains($"data-kb-admin-version=\"{code}:1\"", page, StringComparison.Ordinal);
        var id = await Kit.ScalarAsync<int>("SELECT v.TemplateVersionId FROM dbo.KB_DiaryTemplateVersions v JOIN dbo.KB_DiaryTemplates t ON t.TemplateId = v.TemplateId WHERE t.Code = @p0", code);
        Assert.Equal("Draft", await Kit.ScalarAsync<string>("SELECT StatusCode FROM dbo.KB_DiaryTemplateVersions WHERE TemplateVersionId = @p0", id));
        Assert.Equal(1, await AuditCountAsync("TemplateVersion.Imported", id.ToString(System.Globalization.CultureInfo.InvariantCulture)));

        using (var export = await client.Http.GetAsync(new Uri($"/admin/templates/{id}/export", UriKind.Relative), Ct))
        {
            Assert.Equal(HttpStatusCode.OK, export.StatusCode);
            Assert.Contains(code, await export.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        await PostAsync(client, "/admin/templates", $"/admin/templates/{id}/publish", []);
        Assert.Equal("Published", await Kit.ScalarAsync<string>("SELECT StatusCode FROM dbo.KB_DiaryTemplateVersions WHERE TemplateVersionId = @p0", id));
        var twice = await PostAsync(client, "/admin/templates", $"/admin/templates/{id}/publish", []);
        Assert.Contains("data-kb-admin-error", twice, StringComparison.Ordinal);
        await PostAsync(client, "/admin/templates", $"/admin/templates/{id}/retire", []);
        Assert.Equal("Retired", await Kit.ScalarAsync<string>("SELECT StatusCode FROM dbo.KB_DiaryTemplateVersions WHERE TemplateVersionId = @p0", id));

        // An invalid file is refused with the validator's reasons.
        var tokenAgain = await client.GetFormTokenAsync("/admin/templates");
        using (var form = new MultipartFormDataContent())
        {
            form.Add(new StringContent(tokenAgain), "__RequestVerificationToken");
            form.Add(new ByteArrayContent(Encoding.UTF8.GetBytes("{\"template\": {}}")), "file", "broken.json");
            using var response = await client.Http.PostAsync(new Uri("/admin/templates/import", UriKind.Relative), form, Ct);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        }

        Assert.Contains("data-kb-admin-error", await client.GetHtmlAsync("/admin/templates"), StringComparison.Ordinal);
        Assert.Contains("data-kb-admin-industry=\"Hairdressers\"", await client.GetHtmlAsync("/admin/industries"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_dead_stripe_event_is_requeued_and_the_logs_show_it()
    {
        var (admin, client) = await AdminAsync("Admin Webhooks");
        using var _ = client;
        var eventId = "evt_admin_" + Guid.NewGuid().ToString("N")[..12];
        await Kit.ExecuteAsync("""
            INSERT dbo.KB_StripeWebhookEvents (StripeEventId, Endpoint, EventType, EventCreatedUtc, ProcessingStatus, Attempts, LastError)
            VALUES (@p0, 'Platform', 'test.admin_requeue', SYSUTCDATETIME(), 'Dead', 8, N'Simulated failure')
            """, eventId);
        try
        {
            var page = await client.GetHtmlAsync("/admin/transactions");
            Assert.Contains($"data-kb-webhook=\"{eventId}\"", page, StringComparison.Ordinal);
            var id = await Kit.ScalarAsync<long>("SELECT StripeWebhookEventId FROM dbo.KB_StripeWebhookEvents WHERE StripeEventId = @p0", eventId);
            await PostAsync(client, "/admin/transactions", $"/admin/webhooks/{id}/requeue", []);
            Assert.Equal("Pending", await Kit.EventStatusAsync(eventId));
            Assert.Equal(0, await Kit.ScalarAsync<int>("SELECT Attempts FROM dbo.KB_StripeWebhookEvents WHERE StripeEventId = @p0", eventId));
            var again = await PostAsync(client, "/admin/transactions", $"/admin/webhooks/{id}/requeue", []);
            Assert.Contains("data-kb-admin-error", again, StringComparison.Ordinal);

            var logs = await client.GetHtmlAsync("/admin/logs?action=Webhook.");
            Assert.Contains("data-kb-audit-action=\"Webhook.Requeued\"", logs, StringComparison.Ordinal);
            Assert.Equal(admin.UserId, await Kit.ScalarAsync<long>("SELECT ActorUserId FROM dbo.KB_AuditLogs WHERE Action = 'Webhook.Requeued' AND EntityId = @p0", eventId));
        }
        finally
        {
            await Kit.ExecuteAsync("UPDATE dbo.KB_StripeWebhookEvents SET ProcessingStatus = 'Ignored' WHERE StripeEventId = @p0", eventId);
        }

        Assert.Contains("data-kb-admin-transactions", await client.GetHtmlAsync("/admin/transactions?kind=SmsPurchase"), StringComparison.Ordinal);
        Assert.Contains("data-kb-admin-sms-usage", await client.GetHtmlAsync("/admin/sms-pricing"), StringComparison.Ordinal);
        Assert.Contains("data-kb-admin-notification-failures", await client.GetHtmlAsync("/admin/logs"), StringComparison.Ordinal);
    }
}
