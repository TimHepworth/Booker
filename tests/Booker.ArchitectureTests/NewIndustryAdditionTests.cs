using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Booker.ArchitectureTests;

/// <summary>
/// Phase 14, the core architectural test (spec Phase 14, DEVELOPMENT_PLAN Phase 14): the commit that added the
/// Private Music Rehearsal Rooms industry may touch only template, seed and translation files, and every such file is
/// documented in NEW_INDUSTRY_ACCEPTANCE.md. The commit is found from git history (the one that added the template
/// file), so the check needs a clone with history. Tests and documentation in that commit are left out of the
/// comparison: a squash merge folds the phase's tests and report into the same commit as the industry, and neither
/// can change how the product behaves.
/// </summary>
public sealed partial class NewIndustryAdditionTests
{
    private const string TemplateFile = "database/seed/templates/studio.music-rehearsal.v1.json";

    [Fact]
    public void The_new_industry_commit_touches_only_template_seed_and_translation_files_and_each_is_documented()
    {
        if (!Directory.Exists(Path.Combine(Source.Root, ".git")) && !File.Exists(Path.Combine(Source.Root, ".git")))
        {
            Assert.Skip("Needs a git clone with history to find the industry's commit.");
        }

        var commits = Git("log", "--diff-filter=A", "--format=%H", "--", TemplateFile);
        var commit = Assert.Single(commits);
        var changed = Git("show", "--name-only", "--format=", commit).Where(path => !TestsOrDocs().IsMatch(path)).ToList();
        Assert.Contains(TemplateFile, changed);

        var outside = changed.Where(path => !Allowed().IsMatch(path)).ToList();
        Assert.True(outside.Count == 0, "The new industry needed files outside templates, seed data and translations: " + string.Join(", ", outside));

        var documentation = File.ReadAllText(Path.Combine(Source.Root, "docs", "NEW_INDUSTRY_ACCEPTANCE.md"));
        var undocumented = changed.Where(path => !documentation.Contains('`' + path + '`', StringComparison.Ordinal)).ToList();
        Assert.True(undocumented.Count == 0, "Changed but not documented in NEW_INDUSTRY_ACCEPTANCE.md: " + string.Join(", ", undocumented));
    }

    [Fact]
    public void The_allow_list_refuses_engine_controller_procedure_schema_and_diary_files()
    {
        // The paths the spec forbids for a new industry, one of each kind, must all fall outside the allow-list.
        string[] forbidden =
        [
            "src/Booker.Application/Booking/AppointmentBookingService.cs",
            "src/Booker.Application/Booking/AvailabilityService.cs",
            "src/Booker.Application/Booking/ResourceAllocationService.cs",
            "src/Booker.Web/Controllers/DiaryController.cs",
            "database/stored-procedures/KB_SP_Appointment_Create.sql",
            "database/migrations/0004_Booking.sql",
            "src/Booker.Web/wwwroot/js/modules/diary/diary.js",
        ];
        Assert.All(forbidden, path => Assert.DoesNotMatch(Allowed(), path));
        Assert.Matches(Allowed(), TemplateFile);
        Assert.Matches(Allowed(), "database/seed/005_Industries.sql");
        Assert.Matches(Allowed(), "src/Booker.Web/Resources/Localization/SharedResource.fr.resx");
    }

    private static List<string> Git(params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = Source.Root, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, "git " + string.Join(' ', arguments) + ": " + process.StandardError.ReadToEnd());
        return [.. output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
    }

    [GeneratedRegex(@"^(tests/|docs/)")]
    private static partial Regex TestsOrDocs();

    /// <summary>Template files, seed scripts and the translation resources (spec Phase 14: industry definition, template, custom fields, translations, seed data).</summary>
    [GeneratedRegex(@"^(database/seed/templates/[a-z0-9.-]+\.json|database/seed/\d{3}_[A-Za-z]+\.sql|src/Booker\.Web/Resources/Localization/SharedResource(\.[a-z]{2})?\.resx)$")]
    private static partial Regex Allowed();
}
