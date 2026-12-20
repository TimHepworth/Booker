using Booker.Domain.Configuration;

namespace Booker.Application.Configuration;

public sealed record CustomFieldOption(int CustomFieldOptionId, string OptionKey, int SortOrder, bool IsActive, IReadOnlyDictionary<string, string> Labels);

/// <summary>A business's custom field (copied from its template or added by the business).</summary>
public sealed record CustomFieldDefinition(
    int CustomFieldDefinitionId,
    FieldEntity Entity,
    string FieldKey,
    FieldDataType DataType,
    bool IsRequired,
    int? MaxLength,
    decimal? MinValue,
    decimal? MaxValue,
    bool CountsAsAttendees,
    bool ShowInDiary,
    bool ShowInPublicBooking,
    int SortOrder,
    bool IsActive,
    int? SourceTemplateVersionId,
    byte[] RowVersion,
    IReadOnlyDictionary<string, string> Labels,
    IReadOnlyList<CustomFieldOption> Options)
{
    public string Label(string culture, string fallbackCulture) =>
        Labels.TryGetValue(culture, out var label) ? label
        : Labels.TryGetValue(fallbackCulture, out var fallback) ? fallback
        : FieldKey;
}

public sealed record NewCustomField(
    FieldEntity Entity,
    string FieldKey,
    FieldDataType DataType,
    bool IsRequired,
    int? MaxLength,
    decimal? MinValue,
    decimal? MaxValue,
    bool ShowInDiary,
    bool ShowInPublicBooking,
    int SortOrder,
    IReadOnlyDictionary<string, string> Labels,
    IReadOnlyList<NewCustomFieldOption> Options);

public sealed record NewCustomFieldOption(string OptionKey, int SortOrder, IReadOnlyDictionary<string, string> Labels);

public sealed record CustomFieldChanges(
    bool IsRequired,
    int? MaxLength,
    decimal? MinValue,
    decimal? MaxValue,
    bool ShowInDiary,
    bool ShowInPublicBooking,
    int SortOrder,
    bool IsActive,
    IReadOnlyDictionary<string, string> Labels);

/// <summary>One stored value. Exactly one of the value properties is set, matching the field's data type.</summary>
public sealed record CustomFieldValue(
    int CustomFieldDefinitionId,
    string? FieldKey = null,
    string? Text = null,
    decimal? Number = null,
    DateOnly? Date = null,
    bool? Flag = null,
    string? OptionKey = null);

public interface ICustomFieldRepository
{
    Task<IReadOnlyList<CustomFieldDefinition>> ListAsync(int tenantId, FieldEntity? entity = null, CancellationToken cancellationToken = default);

    Task<int> CreateAsync(int tenantId, long actorUserId, NewCustomField field, CancellationToken cancellationToken = default);

    Task<byte[]> UpdateAsync(int tenantId, long actorUserId, int customFieldDefinitionId, byte[] expectedRowVersion, CustomFieldChanges changes, CancellationToken cancellationToken = default);

    /// <summary>Saves a value for an entity, or removes it when every value property is null.</summary>
    Task SetValueAsync(int tenantId, long entityId, CustomFieldValue value, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CustomFieldValue>> ListValuesAsync(int tenantId, FieldEntity entity, long entityId, CancellationToken cancellationToken = default);
}
