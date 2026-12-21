using System.Text.RegularExpressions;

namespace Booker.ArchitectureTests;

/// <summary>Theming, localisation and industry-independence rules (spec §10, §11, §12; ADR-012, ADR-013).</summary>
public sealed partial class PresentationRulesTests
{
    private const string BrandName = "KeyBooker";
    private static readonly string[] EngineFolders = ["src/Booker.Domain", "src/Booker.Application", "src/Booker.Infrastructure"];

    [Fact]
    public void Colours_are_defined_only_in_the_design_tokens()
    {
        var offenders = Source.Files("src/Booker.Web/wwwroot", "*.css")
            .Concat(Source.Files("src/Booker.Web/wwwroot", "*.js"))
            .Concat(Source.Files("src/Booker.Web/Views", "*.cshtml"))
            .Where(f => !f.EndsWith("tokens.css", StringComparison.Ordinal))
            .Where(f => LiteralColour().IsMatch(File.ReadAllText(f)))
            .Select(Source.Relative)
            .ToList();
        Assert.True(offenders.Count == 0, "Literal colours outside tokens.css: " + string.Join(", ", offenders));
    }

    [Fact]
    public void Views_do_not_use_inline_styles_or_scripts_without_a_nonce()
    {
        foreach (var file in Source.Files("src/Booker.Web/Views", "*.cshtml"))
        {
            var html = File.ReadAllText(file);
            Assert.False(Regex.IsMatch(html, @"\sstyle\s*=", RegexOptions.IgnoreCase), $"{Source.Relative(file)} uses style=.");
            Assert.False(Regex.IsMatch(html, @"\son(click|load|change|submit)\s*=", RegexOptions.IgnoreCase), $"{Source.Relative(file)} uses an inline event handler.");
            foreach (Match script in Regex.Matches(html, @"<script(?![^>]*\ssrc=)[^>]*>", RegexOptions.IgnoreCase))
            {
                Assert.Contains("nonce", script.Value, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void Every_post_form_carries_an_antiforgery_token()
    {
        foreach (var file in Source.Files("src/Booker.Web/Views", "*.cshtml"))
        {
            foreach (Match form in Regex.Matches(File.ReadAllText(file), @"<form\b[^>]*>", RegexOptions.IgnoreCase))
            {
                if (form.Value.Contains("method=\"post\"", StringComparison.OrdinalIgnoreCase))
                {
                    Assert.True(form.Value.Contains("asp-antiforgery=\"true\"", StringComparison.Ordinal), $"{Source.Relative(file)}: {form.Value}");
                }
            }
        }
    }

    [Fact]
    public void Views_do_not_hard_code_visible_English_text()
    {
        // Text between tags must come from the localiser (@L["..."]) or the model.
        var offenders = new List<string>();
        // The developer mailbox is a Development-only tool that customers never see.
        foreach (var file in Source.Files("src/Booker.Web/Views", "*.cshtml").Where(f => !Source.Relative(f).Contains("/DevMailbox/", StringComparison.Ordinal)))
        {
            var html = Regex.Replace(File.ReadAllText(file), @"<script[\s\S]*?</script>|@\*[\s\S]*?\*@|<!--[\s\S]*?-->", string.Empty);
            foreach (Match text in Regex.Matches(html, @">\s*([A-Za-z][A-Za-z ,'.!?]{3,})\s*<"))
            {
                if (text.Groups[1].Value.Trim() == BrandName)
                {
                    continue; // The brand is the same in every language.
                }

                offenders.Add($"{Source.Relative(file)}: \"{text.Groups[1].Value.Trim()}\"");
            }
        }

        Assert.True(offenders.Count == 0, "Hard-coded text:\n" + string.Join('\n', offenders));
    }

    [Fact]
    public void Core_layers_contain_no_industry_specific_logic()
    {
        var offenders = EngineFolders
            .SelectMany(folder => Source.Files(folder, "*.cs"))
            .Concat(Source.Files("database/stored-procedures", "*.sql"))
            .Select(f => (File: f, Match: IndustryTerm().Match(File.ReadAllText(f))))
            .Where(x => x.Match.Success)
            .Select(x => $"{Source.Relative(x.File)}: {x.Match.Value}")
            .ToList();
        Assert.True(offenders.Count == 0, "Industry terms in the engine:\n" + string.Join('\n', offenders));
    }

    [Fact]
    public void The_diary_is_one_generic_module_driven_by_configuration()
    {
        // Spec §14 and the Phase 5 acceptance: switching template changes the diary's configuration, never its code.
        var files = Source.Files("src/Booker.Web/wwwroot/js/modules/diary", "*.js")
            .Concat(Source.Files("src/Booker.Web/Views/Diary", "*.cshtml"))
            .Concat(Source.Files("src/Booker.Application/Diary", "*.cs"))
            .Append(Path.Combine(Source.Root, "src", "Booker.Web", "Controllers", "DiaryController.cs"))
            .ToList();
        Assert.NotEmpty(files);
        var offenders = files
            .Select(f => (File: f, Match: DiaryForbidden().Match(File.ReadAllText(f))))
            .Where(x => x.Match.Success)
            .Select(x => $"{Source.Relative(x.File)}: {x.Match.Value}")
            .ToList();
        Assert.True(offenders.Count == 0, "Industry or template knowledge in the diary:\n" + string.Join('\n', offenders));
        // No second diary: only the page entry point and the one module folder.
        Assert.All(Source.Files("src/Booker.Web/wwwroot/js", "*diary*.js").Select(Source.Relative),
            f => Assert.True(f == "src/Booker.Web/wwwroot/js/diary-page.js" || f.StartsWith("src/Booker.Web/wwwroot/js/modules/diary/", StringComparison.Ordinal), f));
    }

    [GeneratedRegex(@"\b(salon|barber|hairdress\w*|dentist|dental|physio\w*|garage|mechanic|veterinar\w*|vet|clinic|patient|tutor\w*|massage|beauty|spa|stylist|instructor|rehearsal|studio|IndustryCode|TemplateCode|CategoryCode)\b", RegexOptions.IgnoreCase)]
    private static partial Regex DiaryForbidden();

    [GeneratedRegex(@"#[0-9a-fA-F]{3,8}\b(?![\w-])|\brgba?\s*\(|\bhsla?\s*\(")]
    private static partial Regex LiteralColour();

    [GeneratedRegex(@"\b(salon|barber|hairdress\w*|dentist|dental|physio\w*|garage|mechanic|veterinar\w*|vet|clinic|patient|tutor\w*|massage|beauty|spa|chiropract\w*|osteopath\w*|podiatr\w*|counsell\w*|psycho\w*|hypno\w*|yoga|pilates|dance|martial|accountant\w*|solicitor\w*|mortgage\w*|plumb\w*|electrician\w*|pest|bicycle|estate|letting|surveyor\w*|viewing\w*|photograph\w*|podcast\w*|recording|bridal|tailor\w*|dressmak\w*|jewell\w*)\b", RegexOptions.IgnoreCase)]
    private static partial Regex IndustryTerm();
}
