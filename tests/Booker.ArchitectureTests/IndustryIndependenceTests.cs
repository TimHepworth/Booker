using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Booker.ArchitectureTests;

/// <summary>
/// The core architectural test (CLAUDE.md): a new industry must be addable through configuration alone. So no
/// application code may name a template, an industry or a business category. Codes are read from the seed data
/// and template files, so adding an industry or template extends the check automatically.
/// </summary>
public sealed partial class IndustryIndependenceTests
{
    private static readonly string[] CodeFilePatterns = ["*.cs", "*.cshtml", "*.js"];

    [Fact]
    public void Application_code_never_names_a_template_industry_or_category()
    {
        var codes = TemplateCodes().Concat(SeedCodes("005_Industries.sql")).Concat(SeedCodes("003_BusinessCategories.sql")).ToList();
        Assert.True(codes.Count > 20, "Expected to find the seeded codes.");

        var offenders = new List<string>();
        foreach (var file in CodeFilePatterns.SelectMany(p => Source.Files("src", p).Concat(Source.Files("tools", p))))
        {
            var text = File.ReadAllText(file);
            foreach (var code in codes)
            {
                if (text.Contains('"' + code + '"', StringComparison.Ordinal) || text.Contains('\'' + code + '\'', StringComparison.Ordinal))
                {
                    offenders.Add($"{Source.Relative(file)}: {code}");
                }
            }
        }

        Assert.True(offenders.Count == 0, "Industry-specific code found:" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void Booking_code_has_no_branches_on_industry_or_template_identity()
    {
        // Comparing these properties with a literal, or switching on them, would be industry-specific logic.
        var offenders = Source.Files("src", "*.cs")
            .Where(f => IdentityBranch().IsMatch(File.ReadAllText(f)))
            .Select(Source.Relative)
            .ToList();

        Assert.True(offenders.Count == 0, "Branches on industry or template code in: " + string.Join(", ", offenders));
    }

    [Fact]
    public void Booking_engine_knows_nothing_of_subscriptions_industries_or_templates()
    {
        // ARCHITECTURE §7.1 and §9.3: the engine sees a BookingConfiguration of flags and numbers. Limits reach it only
        // through IBookingCommandGuard and the capability filter, never by plan, industry or template name. Payments
        // (§10) drive the engine from outside, through holds it already has; the engine never knows about Stripe.
        var engineFolders = new[] { Path.Combine("src", "Booker.Application", "Booking"), Path.Combine("src", "Booker.Domain", "Booking") };
        var offenders = engineFolders
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(Source.Root, folder), "*.cs", SearchOption.AllDirectories))
            .Where(f => EngineForbidden().IsMatch(File.ReadAllText(f)))
            .Select(Source.Relative)
            .ToList();

        Assert.True(offenders.Count == 0, "Booking engine files that refer to entitlements, plans, payments, industries or templates: " + string.Join(", ", offenders));
    }

    [Fact]
    public void Application_code_never_names_a_subscription_plan()
    {
        // Spec §22 and ARCHITECTURE §9: code asks whether a feature is on or what a limit is, never which plan a business
        // is on, so plans can be renamed, added or repriced as data.
        var plans = PlanRow().Matches(File.ReadAllText(Path.Combine(Source.Root, "database", "seed", "007_SubscriptionPlans.sql")))
            .Select(m => m.Groups["code"].Value).ToList();
        Assert.Equal(3, plans.Count);

        var offenders = CodeFilePatterns.SelectMany(p => Source.Files("src", p).Concat(Source.Files("tools", p)))
            .SelectMany(file => plans
                .Where(plan => File.ReadAllText(file).Contains('"' + plan + '"', StringComparison.Ordinal) || File.ReadAllText(file).Contains('\'' + plan + '\'', StringComparison.Ordinal))
                .Select(plan => $"{Source.Relative(file)}: {plan}"))
            .ToList();

        Assert.True(offenders.Count == 0, "Plan names found in code:" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    private static IEnumerable<string> TemplateCodes() =>
        Directory.EnumerateFiles(Path.Combine(Source.Root, "database", "seed", "templates"), "*.json")
            .Select(f => JsonNode.Parse(File.ReadAllText(f))!["template"]!["code"]!.GetValue<string>());

    private static IEnumerable<string> SeedCodes(string seedFile) =>
        SeedRow().Matches(File.ReadAllText(Path.Combine(Source.Root, "database", "seed", seedFile))).Select(m => m.Groups["code"].Value);

    [GeneratedRegex(@"^\s*\(\d+,\s*'(?<code>[A-Za-z]+)'", RegexOptions.Multiline)]
    private static partial Regex SeedRow();

    [GeneratedRegex(@"^\s*\(\d+,\s*'(?<code>[A-Za-z]+)',\s*\d+,", RegexOptions.Multiline)]
    private static partial Regex PlanRow();

    [GeneratedRegex(@"Entitlement|Subscription|Payments|Stripe|""(Free|Standard|Professional)""|\bIndustry(Id|Code)\b|\bTemplateCode\b|TemplateVersionId|CategoryCode")]
    private static partial Regex EngineForbidden();

    [GeneratedRegex(@"(IndustryCode|TemplateCode|CategoryCode)\s*(==\s*""|!=\s*""|\.Equals\(\s*""|is\s+""|switch)")]
    private static partial Regex IdentityBranch();
}
