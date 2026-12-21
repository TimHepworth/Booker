using System.Text.RegularExpressions;
using Booker.Application.Templates;
using Booker.Domain.Configuration;
using Booker.Tests.Shared;

namespace Booker.UnitTests.Templates;

/// <summary>The industry catalogue (Phase 7): one platform template per business category, every industry covered once.</summary>
public sealed partial class SeedTemplateTests
{
    private static readonly string[] FileNames =
    [
        "salon.treatment.v1.json",
        "health.clinical.v1.json",
        "therapy.counselling.v1.json",
        "coaching.personal.v1.json",
        "classes.group.v1.json",
        "education.lessons.v1.json",
        "professional.consultation.v1.json",
        "mobile.onsite.v1.json",
        "workshop.repairs.v1.json",
        "property.viewings.v1.json",
        "studio.creative.v1.json",
        "fittings.personal.v1.json",
    ];

    public static TheoryData<string> Files => new(FileNames);

    [Theory]
    [MemberData(nameof(Files))]
    public void Seed_template_is_valid_against_the_reference_data(string file)
    {
        var json = File.ReadAllText(Path.Combine(TemplateTestData.TemplatesFolder, file));

        var result = TemplateTestData.Validator().Validate(json, new TemplateReferenceData(Categories().Values.ToHashSet(), Industries().Keys.ToHashSet()));

        Assert.True(result.IsValid, string.Join(Environment.NewLine, result.Errors));
    }

    [Fact]
    public void Every_seed_template_file_name_matches_its_code_and_version()
    {
        var validator = TemplateTestData.Validator();
        foreach (var path in Directory.GetFiles(TemplateTestData.TemplatesFolder, "*.json"))
        {
            var document = validator.Validate(File.ReadAllText(path)).Document;
            Assert.NotNull(document);
            Assert.Equal($"{document.Template.Code}.v{document.Template.Version}.json", Path.GetFileName(path));
        }
    }

    [Fact]
    public void There_is_one_template_per_category_and_every_industry_is_in_exactly_one_template_of_its_category()
    {
        var documents = Documents();
        var categories = Categories();
        var industries = Industries();

        Assert.Equal(FileNames.Length, Directory.GetFiles(TemplateTestData.TemplatesFolder, "*.json").Length);
        Assert.Equal(categories.Values.Order(), documents.Select(d => d.Template.Category).Order());

        var listed = documents.SelectMany(d => d.Template.Industries.Select(i => (Industry: i, d.Template.Category))).ToList();
        Assert.Equal(industries.Keys.Order(), listed.Select(l => l.Industry).Order());
        foreach (var (industry, category) in listed)
        {
            Assert.Equal(categories[industries[industry]], category);
        }
    }

    [Fact]
    public void Every_category_has_at_least_four_industries_with_names_in_english_and_french()
    {
        var sql = IndustriesSql();
        foreach (var group in Industries().GroupBy(i => i.Value))
        {
            Assert.True(group.Count() >= 4, $"Category {group.Key} has {group.Count()} industries.");
        }

        foreach (var code in Industries().Keys)
        {
            Assert.Contains($"('Industry.{code}.Name', 'en-GB',", sql, StringComparison.Ordinal);
            Assert.Contains($"('Industry.{code}.Name', 'fr-FR',", sql, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Templates_are_configuration_only_and_use_the_capabilities_their_category_is_known_for()
    {
        // TEMPLATE_SCHEMA §7: the key capabilities of each category, all from the one shared catalogue.
        var expected = new Dictionary<string, string[]>
        {
            ["SalonTreatment"] = ["StaffAllocation", "MultipleServices", "Buffers"],
            ["HealthcareClinical"] = ["StaffAllocation", "ResourceAllocation", "LinkedAppointments", "ConfidentialDetails", "ServiceRecipients"],
            ["TherapyCounselling"] = ["StaffAllocation", "Recurrence", "ConfidentialDetails", "OnlineMeetings", "SessionPackages"],
            ["PersonalTrainingCoaching"] = ["StaffAllocation", "Recurrence", "SessionPackages", "GroupSessions", "CustomerPremises"],
            ["ClassesGroupSessions"] = ["GroupSessions", "Recurrence", "WaitingList", "AttendanceTracking", "StaffAllocation", "ResourceAllocation"],
            ["EducationLessons"] = ["StaffAllocation", "Recurrence", "SessionPackages", "SchedulePeriods", "ServiceRecipients"],
            ["ProfessionalConsultations"] = ["StaffAllocation", "OnlineMeetings", "LinkedAppointments", "ConfidentialDetails"],
            ["MobileOnsite"] = ["StaffAllocation", "CustomerPremises", "TravelBuffer", "ServiceAreas", "VariableDuration", "JobStages"],
            ["WorkshopRepairs"] = ["StaffAllocation", "ResourceAllocation", "VariableDuration", "JobStages", "LinkedAppointments", "ServiceRecipients"],
            ["PropertyViewings"] = ["StaffAllocation", "CustomerPremises", "TravelBuffer", "GroupSessions", "ServiceRecipients"],
            ["StudioCreative"] = ["ResourceAllocation", "StaffAllocation", "Buffers", "VariableDuration", "TimeBasedPricing", "Deposits"],
            ["FittingsPersonal"] = ["StaffAllocation", "ResourceAllocation", "LinkedAppointments", "CustomerHistory"],
        };

        foreach (var document in Documents())
        {
            Assert.All(document.Capabilities.Keys, code => Assert.NotNull(CapabilityCatalog.Find(code)));
            var missing = expected[document.Template.Category].Except(document.Capabilities.Keys).ToList();
            Assert.True(missing.Count == 0, $"{document.Template.Code} lacks {string.Join(", ", missing)}");
        }
    }

    private static List<TemplateDocument> Documents()
    {
        var validator = TemplateTestData.Validator();
        return [.. FileNames.Select(f => validator.Validate(File.ReadAllText(Path.Combine(TemplateTestData.TemplatesFolder, f))).Document!)];
    }

    private static string SeedFolder => Path.Combine(RepositoryRoot.Find(), "database", "seed");

    private static string IndustriesSql() => File.ReadAllText(Path.Combine(SeedFolder, "005_Industries.sql"));

    /// <summary>Category id → code, from the category seed script.</summary>
    private static Dictionary<int, string> Categories() =>
        CategoryRow().Matches(File.ReadAllText(Path.Combine(SeedFolder, "003_BusinessCategories.sql")))
            .ToDictionary(m => int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), m => m.Groups[2].Value);

    /// <summary>Industry code → category id, from the industry seed script.</summary>
    private static Dictionary<string, int> Industries() =>
        IndustryRow().Matches(IndustriesSql())
            .ToDictionary(m => m.Groups[2].Value, m => int.Parse(m.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture));

    [GeneratedRegex(@"\((\d+),\s*'([A-Za-z]+)',\s*(\d+)\)")]
    private static partial Regex CategoryRow();

    [GeneratedRegex(@"\((\d+), '([A-Za-z]+)', (\d+), \d+\)")]
    private static partial Regex IndustryRow();
}
