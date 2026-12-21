using System.Text.Json.Nodes;
using Booker.Application.Templates;
using Booker.Domain.Configuration;
using Booker.Domain.Exceptions;
using Booker.Tests.Shared;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>Template import, publish, retire, export and immutability (TEMPLATE_SCHEMA §5–6) against SQL Server.</summary>
public sealed class TemplateStorageTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly int[] RefusalNumbers = [547, 50410];

    private IServiceProvider Services => sql.Web.Services;

    [Fact]
    public async Task Seed_templates_are_published_and_their_industries_can_be_chosen()
    {
        using var scope = Services.CreateScope();
        var templates = scope.ServiceProvider.GetRequiredService<ITemplateRepository>();
        var reference = scope.ServiceProvider.GetRequiredService<IReferenceDataRepository>();

        var salon = await templates.FindAsync("salon.treatment", cancellationToken: Ct);
        var education = await templates.FindAsync("education.lessons", cancellationToken: Ct);
        var industries = await reference.ListIndustriesAsync(Ct);

        Assert.Equal(TemplateVersionStatus.Published, salon!.Status);
        Assert.Equal(TemplateVersionStatus.Published, education!.Status);
        Assert.Equal(salon.TemplateVersionId, industries.Single(i => i.Code == "Hairdressers").CurrentTemplateVersionId);
        Assert.Equal(education.TemplateVersionId, industries.Single(i => i.Code == "MusicTeachers").CurrentTemplateVersionId);
        Assert.Equal(12, (await reference.ListCategoriesAsync(Ct)).Count);
    }

    [Fact]
    public async Task Capability_catalogue_in_the_database_matches_the_code()
    {
        using var scope = Services.CreateScope();
        var stored = await scope.ServiceProvider.GetRequiredService<IReferenceDataRepository>().ListCapabilitiesAsync(Ct);

        Assert.Equal(CapabilityCatalog.All.Select(c => c.Code), stored.Select(c => c.Code));
        foreach (var definition in CapabilityCatalog.All)
        {
            var record = stored.Single(c => c.Code == definition.Code);
            Assert.Equal(definition.SchemaVersion, record.ParameterSchemaVersion);
            Assert.Equal(definition.RequiredFeatureKeys.Order(), record.RequiredFeatureKeys.Order());
        }
    }

    [Fact]
    public async Task Export_returns_exactly_what_was_imported_and_the_tables_match_the_file()
    {
        var json = NewTemplate(out var code);
        using var scope = Services.CreateScope();
        var importer = scope.ServiceProvider.GetRequiredService<TemplateImporter>();
        var templates = scope.ServiceProvider.GetRequiredService<ITemplateRepository>();

        var result = await importer.ImportAsync(json, publish: true, cancellationToken: Ct);
        var exported = await templates.ExportAsync(result.TemplateVersionId, Ct);
        var snapshot = (await templates.GetAsync(result.TemplateVersionId, Ct))!;
        var document = TemplateValidatorFor(scope).Validate(json).Document!;

        Assert.Equal(json, exported);
        Assert.Equal(code, snapshot.TemplateCode);
        Assert.Equal(TemplateVersionStatus.Published, snapshot.Status);
        Assert.Equal(document.Diary.SlotIntervalMinutes, snapshot.Diary.SlotIntervalMinutes);
        Assert.Equal(document.Diary.DayStartLocal, snapshot.Diary.DayStartLocal);
        Assert.Equal(document.BookingRules.MinNoticeMinutes, snapshot.BookingRules.MinNoticeMinutes);
        Assert.Equal(document.Capabilities.Keys.Order(), snapshot.Capabilities.Select(c => c.Code).Order());
        Assert.Equal(document.DefaultServices.Select(s => s.Key), snapshot.Services.Select(s => s.Key));
        Assert.Equal(document.Fields.Count, snapshot.Fields.Count);
        Assert.Equal(document.PublicBooking.Steps, snapshot.PublicBookingSteps);
        Assert.Equal(document.Display.Palette, snapshot.Display.Palette);
        Assert.Equal(document.Overridable, snapshot.Overridable);
        Assert.Equal("Stylist", snapshot.Terminology.Find("en-GB", "Term.Staff")!.Singular);
        Assert.Equal("Coiffeurs", snapshot.Terminology.Find("fr-FR", "Term.Staff")!.Plural);
        Assert.Equal("Coupe et brushing", snapshot.Translate("fr-FR", "Service.CutAndFinish.Name"));
        Assert.Equal(TemplateImporter.Hash(json), (await templates.FindAsync(code, 1, Ct))!.SourceHash);
    }

    [Fact]
    public async Task Importing_a_published_version_again_is_skipped_when_unchanged_and_refused_when_changed()
    {
        var json = NewTemplate(out var code);
        using var scope = Services.CreateScope();
        var importer = scope.ServiceProvider.GetRequiredService<TemplateImporter>();
        var templates = scope.ServiceProvider.GetRequiredService<ITemplateRepository>();
        var first = await importer.ImportAsync(json, publish: true, cancellationToken: Ct);

        var again = await importer.ImportAsync(json, publish: true, cancellationToken: Ct);
        var changed = json.Replace("\"minNoticeMinutes\": 60", "\"minNoticeMinutes\": 120", StringComparison.Ordinal);

        Assert.Equal(TemplateImportOutcome.Unchanged, again.Outcome);
        Assert.Equal(first.TemplateVersionId, again.TemplateVersionId);
        await Assert.ThrowsAsync<ImmutableRecordException>(() => importer.ImportAsync(changed, publish: true, cancellationToken: Ct));
        // The procedure refuses it too, without the importer's check.
        await Assert.ThrowsAsync<ImmutableRecordException>(() => templates.ImportAsync(changed, TemplateImporter.Hash(changed), Ct));
        await Assert.ThrowsAsync<ImmutableRecordException>(() => templates.PublishAsync(first.TemplateVersionId, null, Ct));
    }

    [Fact]
    public async Task A_draft_can_be_replaced_until_it_is_published()
    {
        var json = NewTemplate(out var code);
        using var scope = Services.CreateScope();
        var importer = scope.ServiceProvider.GetRequiredService<TemplateImporter>();
        var templates = scope.ServiceProvider.GetRequiredService<ITemplateRepository>();

        var draft = await importer.ImportAsync(json, publish: false, cancellationToken: Ct);
        var changed = json.Replace("\"minNoticeMinutes\": 60", "\"minNoticeMinutes\": 120", StringComparison.Ordinal);
        var replaced = await importer.ImportAsync(changed, publish: false, cancellationToken: Ct);

        var stored = (await templates.GetAsync(replaced.TemplateVersionId, Ct))!;
        Assert.Equal(TemplateVersionStatus.Draft, stored.Status);
        Assert.Equal(120, stored.BookingRules.MinNoticeMinutes);
        Assert.NotEqual(draft.TemplateVersionId, replaced.TemplateVersionId);
        Assert.Null(await templates.GetAsync(draft.TemplateVersionId, Ct));
        Assert.Null(await templates.FindAsync(code, cancellationToken: Ct)); // nothing published yet
    }

    [Fact]
    public async Task Published_rows_cannot_be_changed_even_by_an_administrator()
    {
        var json = NewTemplate(out _);
        using var scope = Services.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<TemplateImporter>().ImportAsync(json, publish: true, cancellationToken: Ct);
        var id = result.TemplateVersionId;
        await using var admin = await sql.OpenAdminAsync();

        foreach (var statement in new[]
        {
            $"UPDATE dbo.KB_DiaryTemplateVersions SET SlotIntervalMinutes = 30 WHERE TemplateVersionId = {id}",
            $"UPDATE dbo.KB_DiaryTemplateFeatures SET IsEnabled = 0 WHERE TemplateVersionId = {id}",
            $"DELETE dbo.KB_TemplateServiceRequirements WHERE TemplateVersionId = {id}",
            $"UPDATE dbo.KB_TemplateFieldDefinitions SET IsRequired = 1 WHERE TemplateVersionId = {id}",
            $"DELETE dbo.KB_IndustryTerminology WHERE ScopeCode = 'TemplateVersion' AND ScopeId = {id}",
            $"UPDATE dbo.KB_Translations SET TextValue = N'x' WHERE ScopeCode = 'TemplateVersion' AND ScopeId = {id}",
        })
        {
            await using var command = new SqlCommand(statement, admin);
            var error = await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync(Ct));
            Assert.True(error.Number == 50410, $"{statement} failed with {error.Number}: {error.Message}");
        }
    }

    [Fact]
    public async Task A_published_version_cannot_be_deleted()
    {
        var json = NewTemplate(out _);
        using var scope = Services.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<TemplateImporter>().ImportAsync(json, publish: true, cancellationToken: Ct);
        await using var admin = await sql.OpenAdminAsync();
        await using var command = new SqlCommand(
            $"UPDATE dbo.KB_DiaryTemplates SET CurrentPublishedVersionId = NULL WHERE CurrentPublishedVersionId = {result.TemplateVersionId}; " +
            $"DELETE dbo.KB_DiaryTemplateVersions WHERE TemplateVersionId = {result.TemplateVersionId};", admin);

        // Foreign keys from the version's contents stop it first; the immutability trigger stops it regardless.
        var error = await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync(Ct));

        Assert.Contains(error.Number, RefusalNumbers);
        Assert.NotNull(await scope.ServiceProvider.GetRequiredService<ITemplateRepository>().GetAsync(result.TemplateVersionId, Ct));
    }

    [Fact]
    public async Task Retiring_keeps_the_version_but_removes_it_as_current()
    {
        var json = NewTemplate(out var code);
        using var scope = Services.CreateScope();
        var templates = scope.ServiceProvider.GetRequiredService<ITemplateRepository>();
        var v1 = await scope.ServiceProvider.GetRequiredService<TemplateImporter>().ImportAsync(json, publish: true, cancellationToken: Ct);
        var v2Json = WithVersion(json, 2);
        var v2 = await scope.ServiceProvider.GetRequiredService<TemplateImporter>().ImportAsync(v2Json, publish: true, cancellationToken: Ct);
        Assert.Equal(v2.TemplateVersionId, (await templates.FindAsync(code, cancellationToken: Ct))!.TemplateVersionId);

        await templates.RetireAsync(v2.TemplateVersionId, null, Ct);

        Assert.Equal(TemplateVersionStatus.Retired, (await templates.FindAsync(code, 2, Ct))!.Status);
        Assert.Equal(v1.TemplateVersionId, (await templates.FindAsync(code, cancellationToken: Ct))!.TemplateVersionId);
        await Assert.ThrowsAsync<ImmutableRecordException>(() => templates.RetireAsync(v2.TemplateVersionId, null, Ct));
        Assert.NotNull(await templates.GetAsync(v2.TemplateVersionId, Ct));
    }

    [Fact]
    public async Task A_new_version_must_have_a_higher_number_than_the_published_ones()
    {
        var json = NewTemplate(out _);
        using var scope = Services.CreateScope();
        var importer = scope.ServiceProvider.GetRequiredService<TemplateImporter>();
        await importer.ImportAsync(WithVersion(json, 3), publish: true, cancellationToken: Ct);

        var error = await Assert.ThrowsAsync<DomainValidationException>(() => importer.ImportAsync(WithVersion(json, 2), publish: true, cancellationToken: Ct));

        Assert.Equal("TemplateVersionNotIncreasing", error.ReasonCode);
    }

    [Fact]
    public async Task Invalid_templates_never_reach_the_database()
    {
        var template = JsonNode.Parse(NewTemplate(out var code))!.AsObject();
        template["diary"]!["slotIntervalMinutes"] = 7;
        using var scope = Services.CreateScope();

        var error = await Assert.ThrowsAsync<TemplateValidationException>(() =>
            scope.ServiceProvider.GetRequiredService<TemplateImporter>().ImportAsync(template.ToJsonString(), publish: true, cancellationToken: Ct));

        Assert.Contains(error.Errors, e => e.Code == "Diary.SlotInvalid");
        Assert.Null(await scope.ServiceProvider.GetRequiredService<ITemplateRepository>().FindAsync(code, 1, Ct));
    }

    /// <summary>A copy of the salon template under a new code and with no industries, so publishing it changes nothing shared.</summary>
    internal static string NewTemplate(out string code)
    {
        code = "test.t" + Guid.NewGuid().ToString("N")[..12];
        var json = File.ReadAllText(Path.Combine(RepositoryRoot.Find(), "database", "seed", "templates", "salon.treatment.v1.json"));
        return json
            .Replace("\"code\": \"salon.treatment\"", $"\"code\": \"{code}\"", StringComparison.Ordinal)
            .Replace("\"industries\": [\"Hairdressers\", \"Barbers\", \"NailSalons\", \"BeautyTherapists\", \"MassageTherapists\", \"TattooStudios\", \"DogGroomers\", \"AestheticClinics\"]", "\"industries\": []", StringComparison.Ordinal);
    }

    private static string WithVersion(string json, int version) =>
        json.Replace("\"version\": 1,", $"\"version\": {version},", StringComparison.Ordinal);

    private static TemplateValidator TemplateValidatorFor(IServiceScope scope) => scope.ServiceProvider.GetRequiredService<TemplateValidator>();
}
