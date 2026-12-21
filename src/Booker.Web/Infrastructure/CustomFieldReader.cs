using System.Globalization;
using Booker.Application.Configuration;
using Booker.Domain.Configuration;

namespace Booker.Web.Infrastructure;

/// <summary>Reads the business's custom fields from a posted form (management screens and the public booking page).</summary>
public static class CustomFieldReader
{
    /// <summary>Parses posted values by field key; each problem is reported as (reason code, form key).</summary>
    public static IReadOnlyList<CustomFieldValue> Read(
        IReadOnlyList<CustomFieldDefinition> definitions, Dictionary<string, string?> posted, string namePrefix, Action<string, string> addError)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        ArgumentNullException.ThrowIfNull(posted);
        ArgumentNullException.ThrowIfNull(addError);
        var values = new List<CustomFieldValue>();
        foreach (var definition in definitions)
        {
            var key = namePrefix + "[" + definition.FieldKey + "]";
            var raw = posted.GetValueOrDefault(definition.FieldKey)?.Trim();
            if (string.IsNullOrEmpty(raw) || (definition.DataType == FieldDataType.Boolean && raw == "false"))
            {
                if (definition.IsRequired && definition.DataType != FieldDataType.Boolean)
                {
                    addError("FieldRequired", key);
                }

                values.Add(definition.DataType == FieldDataType.Boolean
                    ? new CustomFieldValue(definition.CustomFieldDefinitionId, Flag: false)
                    : new CustomFieldValue(definition.CustomFieldDefinitionId));
                continue;
            }

            switch (definition.DataType)
            {
                case FieldDataType.Text or FieldDataType.MultilineText:
                    if (raw.Length > (definition.MaxLength ?? 4000))
                    {
                        addError("FieldTooLong", key);
                    }

                    values.Add(new CustomFieldValue(definition.CustomFieldDefinitionId, Text: raw));
                    break;
                case FieldDataType.Number:
                    if (!decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var number)
                        && !decimal.TryParse(raw, NumberStyles.Number, CultureInfo.CurrentCulture, out number))
                    {
                        addError("FieldNumber", key);
                    }
                    else if ((definition.MinValue is { } min && number < min) || (definition.MaxValue is { } max && number > max))
                    {
                        addError("FieldRange", key);
                    }

                    values.Add(new CustomFieldValue(definition.CustomFieldDefinitionId, Number: number));
                    break;
                case FieldDataType.Date:
                    if (!DateOnly.TryParseExact(raw, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                    {
                        addError("FieldDate", key);
                    }

                    values.Add(new CustomFieldValue(definition.CustomFieldDefinitionId, Date: date));
                    break;
                case FieldDataType.Boolean:
                    values.Add(new CustomFieldValue(definition.CustomFieldDefinitionId, Flag: raw == "true"));
                    break;
                case FieldDataType.Choice:
                    if (!definition.Options.Any(o => o.IsActive && o.OptionKey == raw))
                    {
                        addError("FieldChoice", key);
                    }

                    values.Add(new CustomFieldValue(definition.CustomFieldDefinitionId, OptionKey: raw));
                    break;
            }
        }

        return values;
    }
}
