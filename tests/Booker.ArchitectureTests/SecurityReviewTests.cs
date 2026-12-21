using System.Reflection;
using System.Text.RegularExpressions;
using Booker.Domain.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;

namespace Booker.ArchitectureTests;

/// <summary>
/// Phase 15 security review, as standing rules over the code (SECURITY_REVIEW.md): which endpoints anonymous visitors
/// reach, that the business and admin areas always need a signed-in user, where antiforgery is off, and where raw
/// HTML or open redirects could appear.
/// </summary>
public sealed partial class SecurityReviewTests
{
    /// <summary>Controllers with actions open to anonymous visitors, each for a reason recorded in SECURITY_REVIEW.md §2.</summary>
    private static readonly HashSet<string> PublicControllers =
    [
        "AccountController",          // register, sign in, confirm email, reset password
        "HomeController",             // marketing pages, error and status pages
        "I18nController",             // client-side strings
        "PreferencesController",      // language and theme before signing in
        "PublicBookingController",    // the online booking pages (rate limited)
        "DevMailboxController",       // 404 outside Development
        "StripeWebhooksController",   // signature-checked Stripe events
        "SmsCallbacksController",     // signature-checked Twilio callbacks
    ];

    [Fact]
    public void Only_listed_controllers_have_anonymous_actions_and_every_business_and_admin_route_needs_a_user()
    {
        var actions = Actions().ToList();
        Assert.True(actions.Count > 150, $"Only {actions.Count} actions found.");

        var anonymousOutsideList = actions.Where(a => !a.RequiresUser && !PublicControllers.Contains(a.Controller)).Select(a => a.ToString()).ToList();
        Assert.True(anonymousOutsideList.Count == 0, "Anonymous actions outside the reviewed list:\n" + string.Join('\n', anonymousOutsideList));

        var openBusinessRoutes = actions.Where(a => a.Routes.Any(r => r.StartsWith("/app", StringComparison.Ordinal) || r.StartsWith("/admin", StringComparison.Ordinal)) && !a.RequiresUser)
            .Select(a => a.ToString()).ToList();
        Assert.True(openBusinessRoutes.Count == 0, "Business or admin routes open to anonymous visitors:\n" + string.Join('\n', openBusinessRoutes));

        var adminWithoutRole = actions.Where(a => a.Routes.Any(r => r.StartsWith("/admin", StringComparison.Ordinal)) && !a.Roles.Contains(BookerRole.PlatformAdministrator))
            .Select(a => a.ToString()).ToList();
        Assert.True(adminWithoutRole.Count == 0, "Admin routes without the platform administrator role:\n" + string.Join('\n', adminWithoutRole));
    }

    [Fact]
    public void Antiforgery_is_off_only_for_signature_checked_callbacks()
    {
        var off = typeof(Program).Assembly.GetTypes()
            .Where(t => t.IsSubclassOf(typeof(ControllerBase)))
            .SelectMany(t => new MemberInfo[] { t }.Concat(t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)))
            .Where(m => m.GetCustomAttribute<IgnoreAntiforgeryTokenAttribute>(inherit: true) is not null)
            .Select(m => m is Type type ? type.Name : m.DeclaringType!.Name + "." + m.Name)
            .Order()
            .ToList();
        Assert.Equal(["SmsCallbacksController", "StripeWebhooksController"], off);
    }

    [Fact]
    public void Views_write_raw_html_only_where_reviewed()
    {
        // Diary config: System.Text.Json escapes <, > and & by default, so a name cannot close the script element.
        // Development mailbox: our own email bodies, and the page is 404 outside Development.
        var raw = Source.Files(Path.Combine("src", "Booker.Web", "Views"), "*.cshtml")
            .Where(f => File.ReadAllText(f).Contains("Html.Raw(", StringComparison.Ordinal))
            .Select(Source.Relative)
            .Order()
            .ToList();
        Assert.Equal(["src/Booker.Web/Views/DevMailbox/Message.cshtml", "src/Booker.Web/Views/Diary/Index.cshtml"], raw);
        Assert.DoesNotContain("UnsafeRelaxedJsonEscaping", string.Concat(Source.Files("src", "*.cs*").Select(File.ReadAllText)), StringComparison.Ordinal);
    }

    /// <summary>
    /// Every argument passed to Redirect(...) in a controller, reviewed: constants and our own paths built from ids, the
    /// public booking page's own URL, and Stripe URLs that come from the Stripe API. Return URLs from the request go
    /// through Url.IsLocalUrl and LocalRedirect instead. A new Redirect needs a review and an entry here.
    /// </summary>
    private static readonly HashSet<string> ReviewedRedirects =
    [
        "url.ToString()", "target", "back", "page.Url(choice)", "paymentUrl.ToString()", "Page + anchor",
        "list + \"#item-\" + saved.ToString(CultureInfo.InvariantCulture)", "list",
    ];

    [Fact]
    public void Redirects_never_take_an_address_from_the_request()
    {
        var offenders = Source.Files(Path.Combine("src", "Booker.Web", "Controllers"), "*.cs")
            .SelectMany(f => RedirectCall().Matches(File.ReadAllText(f)).Select(m => (File: Source.Relative(f), Argument: m.Groups["arg"].Value.Trim())))
            .Where(r => !r.Argument.StartsWith('"') && !r.Argument.StartsWith("$\"/", StringComparison.Ordinal) && !ReviewedRedirects.Contains(r.Argument))
            .Select(r => $"{r.File}: Redirect({r.Argument})")
            .ToList();
        Assert.True(offenders.Count == 0, "Redirects not yet reviewed:\n" + string.Join('\n', offenders));
    }

    private sealed record ActionInfo(string Controller, string Action, IReadOnlyList<string> Routes, bool RequiresUser, IReadOnlySet<string> Roles)
    {
        public override string ToString() => $"{Controller}.{Action} {string.Join(", ", Routes)}";
    }

    private static IEnumerable<ActionInfo> Actions()
    {
        foreach (var controller in typeof(Program).Assembly.GetTypes().Where(t => !t.IsAbstract && t.IsSubclassOf(typeof(ControllerBase))))
        {
            var classRoute = controller.GetCustomAttribute<RouteAttribute>(inherit: true)?.Template;
            foreach (var method in controller.GetMethods(BindingFlags.Instance | BindingFlags.Public).Where(m => m.DeclaringType != typeof(Controller) && m.DeclaringType != typeof(ControllerBase) && m.DeclaringType != typeof(object)))
            {
                var verbs = method.GetCustomAttributes<HttpMethodAttribute>(inherit: true).ToList();
                if (verbs.Count == 0 || method.GetCustomAttribute<NonActionAttribute>() is not null)
                {
                    continue;
                }

                var routes = verbs.Select(v => Combine(classRoute, v.Template)).ToList();
                var anonymous = method.GetCustomAttributes(inherit: true).OfType<IAllowAnonymous>().Any()
                                || controller.GetCustomAttributes(inherit: true).OfType<IAllowAnonymous>().Any();
                var authorize = method.GetCustomAttributes(inherit: true).OfType<IAuthorizeData>()
                    .Concat(controller.GetCustomAttributes(inherit: true).OfType<IAuthorizeData>()).ToList();
                var roles = authorize.SelectMany(a => (a.Roles ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToHashSet(StringComparer.Ordinal);
                yield return new ActionInfo(controller.Name, method.Name, routes, !anonymous && authorize.Count > 0, roles);
            }
        }
    }

    private static string Combine(string? classRoute, string? template)
    {
        if (template is not null && template.StartsWith('/'))
        {
            return template;
        }

        var prefix = classRoute is null ? string.Empty : "/" + classRoute.TrimStart('/');
        return template is null ? prefix : prefix + "/" + template;
    }

    /// <summary>return Redirect(argument); one level of parentheses inside the argument is allowed.</summary>
    [GeneratedRegex(@"return Redirect\((?<arg>(?:[^()]|\([^()]*\))*)\);")]
    private static partial Regex RedirectCall();
}
