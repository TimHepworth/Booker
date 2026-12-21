using Booker.Application.Configuration;
using Booker.Domain.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>
/// Values for a business's required appointment fields, chosen from each field's type and limits alone, so the
/// catalogue-wide tests can book any template (Phase 14 added the first template with a required field) without
/// knowing which fields it has.
/// </summary>
internal static class RequiredFields
{
    public static async Task<IReadOnlyList<CustomFieldValue>> ForAsync(IServiceProvider services, int tenantId, CancellationToken ct)
    {
        using var scope = services.CreateScope();
        var fields = await scope.ServiceProvider.GetRequiredService<ICustomFieldRepository>().ListAsync(tenantId, FieldEntity.Appointment, ct);
        return [.. fields.Where(f => f.IsRequired && f.IsActive).Select(Value)];
    }

    private static CustomFieldValue Value(CustomFieldDefinition field) => field.DataType switch
    {
        FieldDataType.Number => new CustomFieldValue(field.CustomFieldDefinitionId, field.FieldKey, Number: Math.Max(1, field.MinValue ?? 1)),
        FieldDataType.Date => new CustomFieldValue(field.CustomFieldDefinitionId, field.FieldKey, Date: DateOnly.FromDateTime(DateTime.UtcNow)),
        FieldDataType.Boolean => new CustomFieldValue(field.CustomFieldDefinitionId, field.FieldKey, Flag: true),
        FieldDataType.Choice => new CustomFieldValue(field.CustomFieldDefinitionId, field.FieldKey, OptionKey: field.Options[0].OptionKey),
        _ => new CustomFieldValue(field.CustomFieldDefinitionId, field.FieldKey, Text: "Test"),
    };
}
