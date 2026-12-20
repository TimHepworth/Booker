using Booker.Application.Configuration;
using Booker.Domain.Configuration;
using Booker.Infrastructure.Data;

namespace Booker.Infrastructure.Repositories;

public sealed class CustomFieldRepository(IDatabaseExecutor db) : ICustomFieldRepository
{
    public Task<IReadOnlyList<CustomFieldDefinition>> ListAsync(int tenantId, FieldEntity? entity = null, CancellationToken cancellationToken = default) =>
        db.QueryMultipleAsync(KbProcedures.CustomFieldDefinition.List, async (reader, ct) =>
        {
            var definitions = await reader.ReadAsync(r => new
            {
                Id = r.GetInt32("CustomFieldDefinitionId"),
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
                Active = r.GetBoolean("IsActive"),
                Source = r.GetNullableInt32("SourceTemplateVersionId"),
                RowVersion = r.GetBytes("RowVersion"),
            }, ct).ConfigureAwait(false);
            var labels = await reader.ReadAsync(r => (Id: r.GetInt32("CustomFieldDefinitionId"), Culture: r.GetString("Culture"), Label: r.GetString("Label")), ct).ConfigureAwait(false);
            var options = await reader.ReadAsync(r => (
                OptionId: r.GetInt32("CustomFieldOptionId"), Id: r.GetInt32("CustomFieldDefinitionId"),
                Key: r.GetString("OptionKey"), Sort: (int)r.GetInt16("SortOrder"), Active: r.GetBoolean("IsActive")), ct).ConfigureAwait(false);
            var optionLabels = await reader.ReadAsync(r => (OptionId: r.GetInt32("CustomFieldOptionId"), Culture: r.GetString("Culture"), Label: r.GetString("Label")), ct).ConfigureAwait(false);

            return (IReadOnlyList<CustomFieldDefinition>)[.. definitions.Select(d => new CustomFieldDefinition(
                d.Id, d.Entity, d.Key, d.Type, d.Required, d.MaxLength, d.Min, d.Max, d.Attendees, d.InDiary, d.InPublic, d.Sort,
                d.Active, d.Source, d.RowVersion,
                labels.Where(l => l.Id == d.Id).ToDictionary(l => l.Culture, l => l.Label, StringComparer.OrdinalIgnoreCase),
                [.. options.Where(o => o.Id == d.Id).Select(o => new CustomFieldOption(o.OptionId, o.Key, o.Sort, o.Active,
                    optionLabels.Where(l => l.OptionId == o.OptionId).ToDictionary(l => l.Culture, l => l.Label, StringComparer.OrdinalIgnoreCase)))]))];
        }, new ParameterBuilder().Int("@TenantId", tenantId).VarChar("@EntityType", entity?.ToString(), 20), cancellationToken);

    public async Task<int> CreateAsync(int tenantId, long actorUserId, NewCustomField field, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(field);
        var p = new ParameterBuilder()
            .Int("@TenantId", tenantId)
            .BigInt("@ActorUserId", actorUserId)
            .VarChar("@EntityType", field.Entity.ToString(), 20)
            .VarChar("@FieldKey", field.FieldKey, 50)
            .VarChar("@DataType", field.DataType.ToString(), 20)
            .Bit("@IsRequired", field.IsRequired)
            .SmallInt("@MaxLength", checked((short?)field.MaxLength))
            .Decimal("@MinValue", field.MinValue)
            .Decimal("@MaxValue", field.MaxValue)
            .Bit("@ShowInDiary", field.ShowInDiary)
            .Bit("@ShowInPublicBooking", field.ShowInPublicBooking)
            .SmallInt("@SortOrder", checked((short)field.SortOrder))
            .CultureTexts("@Labels", field.Labels.Select(l => (l.Key, "Label", l.Value)))
            .FieldOptions("@Options", field.Options.SelectMany(o => o.Labels.Select(l => (o.OptionKey, checked((short)o.SortOrder), l.Key, l.Value))))
            .OutputInt("@CustomFieldDefinitionId");
        await db.ExecuteNonQueryAsync(KbProcedures.CustomFieldDefinition.Create, p, cancellationToken).ConfigureAwait(false);
        return p.GetOutput<int>("@CustomFieldDefinitionId");
    }

    public async Task<byte[]> UpdateAsync(int tenantId, long actorUserId, int customFieldDefinitionId, byte[] expectedRowVersion, CustomFieldChanges changes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var p = new ParameterBuilder()
            .Int("@TenantId", tenantId)
            .BigInt("@ActorUserId", actorUserId)
            .Int("@CustomFieldDefinitionId", customFieldDefinitionId)
            .Binary("@ExpectedRowVersion", expectedRowVersion, 8)
            .Bit("@IsRequired", changes.IsRequired)
            .SmallInt("@MaxLength", checked((short?)changes.MaxLength))
            .Decimal("@MinValue", changes.MinValue)
            .Decimal("@MaxValue", changes.MaxValue)
            .Bit("@ShowInDiary", changes.ShowInDiary)
            .Bit("@ShowInPublicBooking", changes.ShowInPublicBooking)
            .SmallInt("@SortOrder", checked((short)changes.SortOrder))
            .Bit("@IsActive", changes.IsActive)
            .CultureTexts("@Labels", changes.Labels.Select(l => (l.Key, "Label", l.Value)));
        var rowVersion = await db.QuerySingleAsync(KbProcedures.CustomFieldDefinition.Update, r => r.GetBytes("RowVersion"), p, cancellationToken).ConfigureAwait(false);
        return rowVersion ?? throw new InvalidOperationException($"{KbProcedures.CustomFieldDefinition.Update} returned no row version.");
    }

    public Task SetValueAsync(int tenantId, long entityId, CustomFieldValue value, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(value);
        return db.ExecuteNonQueryAsync(KbProcedures.CustomFieldValue.Set,
            new ParameterBuilder()
                .Int("@TenantId", tenantId)
                .Int("@CustomFieldDefinitionId", value.CustomFieldDefinitionId)
                .BigInt("@EntityId", entityId)
                .NVarChar("@ValueText", value.Text, 4000)
                .Decimal("@ValueNumber", value.Number)
                .Date("@ValueDate", value.Date)
                .Bit("@ValueBit", value.Flag)
                .VarChar("@OptionKey", value.OptionKey, 50),
            cancellationToken);
    }

    public Task<IReadOnlyList<CustomFieldValue>> ListValuesAsync(int tenantId, FieldEntity entity, long entityId, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.CustomFieldValue.ListForEntity,
            r => new CustomFieldValue(
                r.GetInt32("CustomFieldDefinitionId"),
                r.GetString("FieldKey"),
                r.GetNullableString("ValueText"),
                r.GetNullableDecimal("ValueNumber"),
                r.GetNullableDateOnly("ValueDate"),
                r.GetNullableBoolean("ValueBit"),
                r.GetNullableString("OptionKey")),
            new ParameterBuilder().Int("@TenantId", tenantId).VarChar("@EntityType", entity.ToString(), 20).BigInt("@EntityId", entityId),
            cancellationToken);
}
