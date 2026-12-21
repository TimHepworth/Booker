using Booker.Tests.Shared;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Booker.UnitTests;

/// <summary>English and French must stay complete and in step (spec §20).</summary>
public sealed partial class LocalizationResourceTests
{
    private static readonly string Root = RepositoryRoot.Find();
    private static readonly string ResourceDirectory = Path.Combine(Root, "src", "Booker.Web", "Resources", "Localization");

    private static Dictionary<string, string> Load(string file) =>
        XDocument.Load(Path.Combine(ResourceDirectory, file)).Root!.Elements("data")
            .ToDictionary(e => e.Attribute("name")!.Value, e => e.Element("value")!.Value, StringComparer.Ordinal);

    [Fact]
    public void English_and_French_have_the_same_keys_and_no_empty_values()
    {
        var english = Load("SharedResource.resx");
        var french = Load("SharedResource.fr.resx");

        Assert.Empty(english.Keys.Except(french.Keys));
        Assert.Empty(french.Keys.Except(english.Keys));
        Assert.All(english.Concat(french), pair => Assert.False(string.IsNullOrWhiteSpace(pair.Value), pair.Key));
    }

    /// <summary>
    /// Phase 15 translation review: a French text may be the same as the English one only where the word is the same in
    /// both languages (Date, Description, Notes, Type, Messages...) or is a code or a unit. Anything else that is the same
    /// is an untranslated text. A new entry here needs a reviewer's agreement that it is right in French.
    /// </summary>
    private static readonly string[] SameInBothLanguages =
    [
        "Admin.Actor.Webhook", "Admin.Field.Action", "Admin.Field.Actions", "Admin.Field.Code", "Admin.Field.Kind",
        "Admin.Field.Version", "Admin.Nav", "Admin.Nav.Transactions", "Admin.Sms.Messages", "Admin.Sms.Segments",
        "Admin.TenantStatus.Active", "Attendance.Absent", "Billing.Invoice.Date", "Billing.Invoice.Pdf", "Common.MinutesShort",
        "Common.Pages", "Contacts.KindLabel", "Currency.EUR", "Diary.Editor.Date", "Field.Description", "Field.DurationShort",
        "Field.Note", "Field.ResourceType", "Field.TimeOffKind", "Js.Diary.Editor.Edit", "Notes.Title", "Plan.Name.Standard",
        "Public.Hours", "Public.HoursMinutes", "Public.Minutes", "Public.Places", "ResourceTypes.Title", "Services.Minutes",
        "Sms.Col.Date", "Sms.Col.Message", "Sms.Encoding.Gsm7", "Sms.Encoding.Ucs2", "Sms.Settings.Kind.Confirmation",
    ];

    [Fact]
    public void French_texts_are_translated_except_words_that_are_the_same_in_both_languages()
    {
        var english = Load("SharedResource.resx");
        var french = Load("SharedResource.fr.resx");

        var same = english.Where(p => french.TryGetValue(p.Key, out var fr) && fr == p.Value).Select(p => p.Key).Order(StringComparer.Ordinal).ToList();
        Assert.Empty(same.Except(SameInBothLanguages));
        Assert.Empty(SameInBothLanguages.Except(same));
    }

    [Fact]
    public void Format_placeholders_match_between_languages()
    {
        var english = Load("SharedResource.resx");
        var french = Load("SharedResource.fr.resx");

        foreach (var (key, value) in english)
        {
            var en = Placeholder().Matches(value).Select(m => m.Value).Order().ToList();
            var fr = Placeholder().Matches(french[key]).Select(m => m.Value).Order().ToList();
            Assert.True(en.SequenceEqual(fr), $"Placeholders differ for {key}");
        }
    }

    [Fact]
    public void Every_literal_key_used_in_views_and_controllers_exists()
    {
        var english = Load("SharedResource.resx");
        var web = Path.Combine(Root, "src", "Booker.Web");
        var files = Directory.EnumerateFiles(Path.Combine(web, "Views"), "*.cshtml", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(web, "Controllers"), "*.cs"))
            .Concat(Directory.EnumerateFiles(Path.Combine(web, "Models"), "*.cs"));

        var missing = files
            .SelectMany(f => UsedKey().Matches(File.ReadAllText(f)).Select(m => (File: Path.GetFileName(f), Key: m.Groups["key"].Value)))
            .Where(u => !u.Key.EndsWith('.') && !english.ContainsKey(u.Key))
            .Select(u => $"{u.File}: {u.Key}")
            .Distinct()
            .ToList();

        Assert.Empty(missing);
    }

    [Fact]
    public void Every_tenant_role_and_currency_has_a_label()
    {
        var english = Load("SharedResource.resx");

        Assert.All(typeof(Domain.Tenancy.TenantRoles).GetFields().Select(f => (string)f.GetValue(null)!),
            role => Assert.True(english.ContainsKey("Role." + role), role));
        Assert.All(Domain.Tenancy.Currencies.Supported, c => Assert.True(english.ContainsKey("Currency." + c), c));
    }

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"(?:\bL|localizer)\[""(?<key>[A-Za-z0-9.]+)""|ErrorMessage = ""(?<key>[A-Za-z0-9.]+)""|Name = ""(?<key>Field\.[A-Za-z0-9.]+)""")]
    private static partial Regex UsedKey();
}
