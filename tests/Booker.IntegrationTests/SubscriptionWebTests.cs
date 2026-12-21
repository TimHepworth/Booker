using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Booker.Application.Entitlements;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>
/// Phase 9 through HTTP: the public pricing page, the plan and usage page, the dashboard's usage card, the diary views
/// a plan includes, and a plan limit refused through the staff form with a message, not an error page.
/// </summary>
public sealed partial class SubscriptionWebTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IServiceProvider Services => sql.Web.Services;

    [Fact]
    public async Task The_pricing_page_lists_the_three_plans_with_standard_recommended()
    {
        using var client = new WebClient(sql.Web);

        var monthly = await client.GetHtmlAsync("/pricing");
        Assert.Equal(["Free", "Standard", "Professional"], PlanCards().Matches(monthly).Select(m => m.Groups["code"].Value));
        Assert.Single(Regex.Matches(monthly, "data-kb-recommended"));
        Assert.Contains("£5.99", monthly, StringComparison.Ordinal);
        Assert.Contains("data-kb-feature-row=\"MonthlyAppointments\"", monthly, StringComparison.Ordinal);
        Assert.DoesNotContain("data-kb-saving", monthly, StringComparison.Ordinal);

        var annual = await client.GetHtmlAsync("/pricing?interval=Year");
        Assert.Contains("£59.99", annual, StringComparison.Ordinal);
        Assert.Equal(2, Regex.Count(annual, "data-kb-saving"));
        Assert.Contains("href=\"/register\"", annual, StringComparison.Ordinal);
        Assert.Contains("href=\"/pricing\"", await client.GetHtmlAsync("/"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_free_business_sees_its_usage_and_only_the_day_and_week_diary_views()
    {
        var world = await BookingWorld.CreateAsync(Services, "Web Free Plan", Ct);
        await world.StaffAsync("Sam", Ct);
        await ChangePlanAsync(world.Owner.TenantId, "Free");
        using var client = await SignInAsync(world);

        var plan = await client.GetHtmlAsync("/app/plan");
        Assert.Contains("data-kb-plan=\"Free\"", plan, StringComparison.Ordinal);
        Assert.Matches("data-kb-usage=\"MonthlyAppointments\"[\\s\\S]*?0 of 50", plan);
        Assert.Matches("data-kb-usage=\"MaximumStaff\"[\\s\\S]*?1 of 1", plan);
        Assert.Contains("data-kb-feature=\"AllDiaryViews\"", plan, StringComparison.Ordinal);

        var dashboard = await client.GetHtmlAsync("/app");
        Assert.Contains("0 of 50 appointments created this month", dashboard, StringComparison.Ordinal);
        Assert.Contains("data-kb-nav=\"plan\"", dashboard, StringComparison.Ordinal);

        // At the staff limit the list says so, and adding another bookable member is refused with the reason.
        Assert.Contains("data-kb-limit-hint", await client.GetHtmlAsync("/app/staff"), StringComparison.Ordinal);
        var refused = await client.PostFormAsync("/app/staff/new", "/app/staff/new", StaffFields("Second"));
        Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
        Assert.Contains("limit for bookable staff has been reached", WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync(Ct)), StringComparison.Ordinal);

        var diary = await client.GetHtmlAsync("/app/diary");
        var config = JsonDocument.Parse(ConfigJson().Match(diary).Groups["json"].Value).RootElement;
        Assert.Equal(["Day", "Week"], config.GetProperty("views").EnumerateArray().Select(v => v.GetString()));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.Http.GetAsync(new Uri("/app/diary/feed?start=" + Today + "&days=35", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.Http.GetAsync(new Uri("/app/diary/feed?start=" + Today + "&days=7", UriKind.Relative), Ct)).StatusCode);
    }

    [Fact]
    public async Task A_professional_business_has_every_diary_view_and_no_appointment_limit()
    {
        var world = await BookingWorld.CreateAsync(Services, "Web Professional Plan", Ct);
        using var client = await SignInAsync(world);

        var diary = await client.GetHtmlAsync("/app/diary");
        var config = JsonDocument.Parse(ConfigJson().Match(diary).Groups["json"].Value).RootElement;
        Assert.Equal(["Day", "Week", "Month", "Agenda"], config.GetProperty("views").EnumerateArray().Select(v => v.GetString()));
        Assert.Equal(HttpStatusCode.OK, (await client.Http.GetAsync(new Uri("/app/diary/feed?start=" + Today + "&days=35", UriKind.Relative), Ct)).StatusCode);

        var plan = await client.GetHtmlAsync("/app/plan");
        Assert.Contains("data-kb-plan=\"Professional\"", plan, StringComparison.Ordinal);
        Assert.Contains("0 (unlimited)", plan, StringComparison.Ordinal);
        Assert.DoesNotContain("data-kb-over-limit", plan, StringComparison.Ordinal);

        // The staff form saves (with the empty time-off form beside it left alone).
        var saved = await client.PostFormAsync("/app/staff/new", "/app/staff/new", StaffFields("Third"));
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
    }

    private static Dictionary<string, string> StaffFields(string name)
    {
        var fields = new Dictionary<string, string> { ["Form.DisplayName"] = name, ["Form.ColourKey"] = "blue", ["Form.IsBookable"] = "true" };
        for (var day = 0; day < 7; day++)
        {
            var prefix = "Hours.Days[" + day + "].";
            fields[prefix + "DayOfWeek"] = (day + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            fields[prefix + "IsOpen"] = "true";
            fields[prefix + "Start"] = "09:00";
            fields[prefix + "End"] = "17:00";
        }

        return fields;
    }

    private static string Today => DateTime.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private async Task ChangePlanAsync(int tenantId, string planCode)
    {
        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<SubscriptionService>().ChangePlanAsync(new SubscriptionChange(tenantId, planCode), Ct);
    }

    private async Task<WebClient> SignInAsync(BookingWorld world)
    {
        var client = new WebClient(sql.Web);
        await client.LoginAsync(world.Owner.Email, world.Owner.Password);
        return client;
    }

    [GeneratedRegex("data-kb-plan-card=\"(?<code>[A-Za-z]+)\"")]
    private static partial Regex PlanCards();

    [GeneratedRegex("""<script type="application/json" id="kb-diary-config"[^>]*>(?<json>.*?)</script>""", RegexOptions.Singleline)]
    private static partial Regex ConfigJson();
}
