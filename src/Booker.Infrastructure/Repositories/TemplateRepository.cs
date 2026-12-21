using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Booker.Application.Templates;
using Booker.Domain.Configuration;
using Booker.Infrastructure.Data;

namespace Booker.Infrastructure.Repositories;

public sealed class TemplateRepository(IDatabaseExecutor db) : ITemplateRepository
{
    public async Task<int> ImportAsync(string sourceJson, byte[] sourceHash, CancellationToken cancellationToken = default)
    {
        var p = new ParameterBuilder()
            .NVarChar("@SourceJson", sourceJson, -1)
            .Binary("@SourceHash", sourceHash, 32)
            .OutputInt("@TemplateVersionId");
        await db.ExecuteNonQueryAsync(KbProcedures.TemplateVersion.Import, p, cancellationToken).ConfigureAwait(false);
        return p.GetOutput<int>("@TemplateVersionId");
    }

    public Task PublishAsync(int templateVersionId, long? publishedByUserId, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.TemplateVersion.Publish,
            new ParameterBuilder().Int("@TemplateVersionId", templateVersionId).BigInt("@PublishedByUserId", publishedByUserId), cancellationToken);

    public Task RetireAsync(int templateVersionId, long? retiredByUserId, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.TemplateVersion.Retire,
            new ParameterBuilder().Int("@TemplateVersionId", templateVersionId).BigInt("@RetiredByUserId", retiredByUserId), cancellationToken);

    public Task<TemplateVersionInfo?> FindAsync(string templateCode, int? versionNumber = null, CancellationToken cancellationToken = default) =>
        db.QuerySingleAsync(KbProcedures.TemplateVersion.Find,
            r => new TemplateVersionInfo(r.GetInt32("TemplateVersionId"), r.GetInt32("VersionNumber"),
                r.GetEnum<TemplateVersionStatus>("StatusCode"), r.GetBytes("SourceHash")),
            new ParameterBuilder().VarChar("@Code", templateCode, 100).Int("@VersionNumber", versionNumber),
            cancellationToken);

    public Task<string?> ExportAsync(int templateVersionId, CancellationToken cancellationToken = default) =>
        db.QuerySingleAsync(KbProcedures.TemplateVersion.Export, r => r.GetString("SourceJson"),
            new ParameterBuilder().Int("@TemplateVersionId", templateVersionId), cancellationToken);

    public Task<TemplateSnapshot?> GetAsync(int templateVersionId, CancellationToken cancellationToken = default) =>
        db.QueryMultipleAsync(KbProcedures.TemplateVersion.Get, ReadSnapshotAsync,
            new ParameterBuilder().Int("@TemplateVersionId", templateVersionId), cancellationToken);

    private static async Task<TemplateSnapshot?> ReadSnapshotAsync(MultiResultReader reader, CancellationToken ct)
    {
        var header = await reader.ReadSingleOrDefaultAsync(r => new
        {
            Id = r.GetInt32("TemplateVersionId"),
            Code = r.GetString("TemplateCode"),
            Version = r.GetInt32("VersionNumber"),
            Schema = r.GetString("SchemaVersion"),
            Status = r.GetEnum<TemplateVersionStatus>("StatusCode"),
            Category = r.GetString("CategoryCode"),
            Diary = new DiarySettings(
                r.GetEnum<DiaryView>("DefaultDiaryView"),
                r.GetEnum<DiaryView>("MobileDefaultView"),
                r.GetEnum<DiaryColumnType>("DiaryColumnType"),
                r.GetInt16("DefaultDurationMinutes"),
                r.GetByte("SlotIntervalMinutes"),
                r.GetTimeOnly("DayStartLocal").ToString("HH:mm", CultureInfo.InvariantCulture),
                r.GetTimeOnly("DayEndLocal").ToString("HH:mm", CultureInfo.InvariantCulture)),
            Rules = new BookingRules(
                r.GetInt32("MinNoticeMinutes"),
                r.GetInt16("MaxAdvanceDays"),
                r.GetInt32("CancellationNoticeMinutes"),
                r.GetEnum<InitialAppointmentStatus>("DefaultInitialStatus"),
                r.GetEnum<InitialAppointmentStatus>("PublicInitialStatus"),
                r.GetBoolean("AllowDoubleBookingByStaff")),
            Steps = Deserialize<List<PublicBookingStep>>(r.GetString("PublicBookingStepsJson")),
            Display = Deserialize<DisplaySection>(r.GetString("DisplayConfigJson")),
            Overridable = Deserialize<List<string>>(r.GetString("OverridableJson")),
        }, ct).ConfigureAwait(false);

        if (header is null)
        {
            return null;
        }

        var capabilities = await reader.ReadAsync(r => new TemplateCapability(
            r.GetString("CapabilityCode"), r.GetBoolean("IsEnabled"),
            JsonNode.Parse(r.GetString("ParametersJson"))?.AsObject() ?? []), ct).ConfigureAwait(false);
        var resourceTypes = await reader.ReadAsync(r => new TemplateResourceType(
            r.GetString("ResourceTypeKey"), r.GetBoolean("IsPooled"), r.GetInt16("DefaultCapacity")), ct).ConfigureAwait(false);
        var services = await reader.ReadAsync(r => new
        {
            Key = r.GetString("ServiceKey"),
            Duration = (int)r.GetInt16("DurationMinutes"),
            Pricing = r.GetEnum<PricingMode>("PricingMode"),
            Price = r.GetNullableDecimal("PriceAmount"),
            Preparation = (int)r.GetInt16("PreparationMinutes"),
            Cleanup = (int)r.GetInt16("CleanupMinutes"),
            Capacity = (int)r.GetInt16("Capacity"),
        }, ct).ConfigureAwait(false);
        var requirements = await reader.ReadAsync(r => (
            Service: r.GetString("ServiceKey"),
            Requirement: new TemplateServiceRequirement(r.GetEnum<RequirementKind>("RequirementKind"), r.GetNullableString("ResourceTypeKey"), r.GetByte("Quantity"))), ct).ConfigureAwait(false);
        var fields = await reader.ReadAsync(r => new
        {
            Entity = r.GetEnum<FieldEntity>("EntityType"),
            Key = r.GetString("FieldKey"),
            Type = r.GetEnum<FieldDataType>("DataType"),
            Required = r.GetBoolean("IsRequired"),
            MaxLength = (int?)r.GetNullableInt16("MaxLength"),
            Min = r.GetNullableDecimal("MinValue"),
            Max = r.GetNullableDecimal("MaxValue"),
            Attendees = r.GetBoolean("CountsAsAttendees"),
            InDiary = r.GetBoolean("ShowInDiary"),
            InPublic = r.GetBoolean("ShowInPublicBooking"),
            Sort = (int)r.GetInt16("SortOrder"),
        }, ct).ConfigureAwait(false);
        var options = await reader.ReadAsync(r => (
            Entity: r.GetString("EntityType"), Field: r.GetString("FieldKey"), Option: r.GetString("OptionKey")), ct).ConfigureAwait(false);
        var statuses = await reader.ReadAsync(r => new TemplateStatus(
            r.GetString("StatusCode"), r.GetString("BaseStatusCode"), r.GetString("ColourKey")), ct).ConfigureAwait(false);
        var terms = await reader.ReadAsync(r => (
            Culture: r.GetString("Culture"), Key: r.GetString("TermKey"), Forms: new TermForms(r.GetString("Singular"), r.GetString("Plural"))), ct).ConfigureAwait(false);
        var texts = await reader.ReadAsync(r => (
            Culture: r.GetString("Culture"), Key: r.GetString("TextKey"), Text: r.GetString("TextValue")), ct).ConfigureAwait(false);

        var terminology = new TerminologySet();
        foreach (var term in terms)
        {
            terminology.Add(term.Culture, term.Key, term.Forms);
        }

        return new TemplateSnapshot(
            header.Id, header.Code, header.Version, header.Schema, header.Status, header.Category,
            header.Diary, header.Rules,
            capabilities,
            resourceTypes,
            [.. services.Select(s => new TemplateService(s.Key, s.Duration, s.Pricing, s.Price, s.Preparation, s.Cleanup, s.Capacity,
                [.. requirements.Where(q => q.Service == s.Key).Select(q => q.Requirement)]))],
            [.. fields.Select(f => new TemplateField(f.Entity, f.Key, f.Type, f.Required, f.MaxLength, f.Min, f.Max, f.Attendees, f.InDiary, f.InPublic, f.Sort,
                [.. options.Where(o => o.Entity == f.Entity.ToString() && o.Field == f.Key).Select(o => o.Option)]))],
            statuses,
            header.Steps,
            header.Display,
            header.Overridable,
            terminology,
            texts.GroupBy(t => t.Culture, StringComparer.OrdinalIgnoreCase).ToDictionary(
                g => g.Key,
                g => (IReadOnlyDictionary<string, string>)g.ToDictionary(t => t.Key, t => t.Text, StringComparer.Ordinal),
                StringComparer.OrdinalIgnoreCase));
    }

    private static T Deserialize<T>(string json) =>
        JsonSerializer.Deserialize<T>(json, TemplateValidator.SerializerOptions)
        ?? throw new InvalidOperationException($"Stored template JSON could not be read as {typeof(T).Name}.");
}
