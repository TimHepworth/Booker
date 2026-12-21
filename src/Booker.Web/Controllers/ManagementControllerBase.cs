using System.Globalization;
using Booker.Application.Abstractions;
using Booker.Application.Configuration;
using Booker.Application.Management;
using Booker.Domain.Configuration;
using Booker.Domain.Exceptions;
using Booker.Web.Configuration;
using Booker.Web.Localization;
using Booker.Web.Models;
using Booker.Web.Tenancy;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;

namespace Booker.Web.Controllers;

/// <summary>
/// Shared plumbing for the business-management screens. The tenant and the acting user always come from the
/// verified server-side context; ids in routes and forms are checked again by the stored procedures.
/// </summary>
[RequireTenant]
public abstract class ManagementControllerBase(
    ITenantContext tenant,
    CurrentConfiguration configuration,
    ICustomFieldRepository customFields,
    IStringLocalizer<SharedResource> localizer) : Controller
{
    protected ITenantContext Tenant { get; } = tenant;

    protected IStringLocalizer<SharedResource> L { get; } = localizer;

    protected Actor Actor => new(Tenant.TenantId, Tenant.UserId);

    /// <summary>The business's management features. A business without an industry gets the plain defaults.</summary>
    protected async Task<ManagementFeatures> FeaturesAsync(CancellationToken cancellationToken)
    {
        var resolved = await configuration.GetAsync(cancellationToken).ConfigureAwait(false);
        return resolved is null ? ManagementFeatures.Default : ManagementFeatures.From(resolved);
    }

    protected static byte[]? ParseRowVersion(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        try
        {
            var bytes = Convert.FromBase64String(value);
            return bytes.Length == 8 ? bytes : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    protected static string RowVersionText(byte[] rowVersion) => Convert.ToBase64String(rowVersion);

    /// <summary>Adds a localised error for a reason code (Error.&lt;code&gt;).</summary>
    protected void AddError(string reasonCode, string key = "") =>
        ModelState.AddModelError(key, L["Error." + reasonCode]);

    /// <summary>Turns the expected database refusals into form errors. Anything else propagates.</summary>
    protected bool TryHandle(BookerException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        switch (exception)
        {
            case ConcurrencyConflictException:
                AddError("ConcurrencyConflict");
                return true;
            case DomainValidationException validation:
                AddError(validation.ReasonCode);
                return true;
            case DuplicateKeyException:
                AddError("Duplicate");
                return true;
            default:
                return false;
        }
    }

    /// <summary>Runs several writes as one database transaction, so a failure part-way leaves nothing behind.</summary>
    protected async Task<T> InTransactionAsync<T>(Func<Task<T>> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        var unitOfWork = HttpContext.RequestServices.GetRequiredService<IUnitOfWork>();
        await unitOfWork.BeginAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        try
        {
            var result = await work().ConfigureAwait(false);
            await unitOfWork.CommitAsync(cancellationToken).ConfigureAwait(false);
            return result;
        }
        catch
        {
            await unitOfWork.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    protected void Toast(string key, params object[] arguments) => TempData["Toast"] = L[key, arguments].Value;

    protected Task<IReadOnlyList<CustomFieldDefinition>> FieldDefinitionsAsync(FieldEntity entity, CancellationToken cancellationToken) =>
        ActiveFieldsAsync(entity, cancellationToken);

    private async Task<IReadOnlyList<CustomFieldDefinition>> ActiveFieldsAsync(FieldEntity entity, CancellationToken cancellationToken) =>
        [.. (await customFields.ListAsync(Tenant.TenantId, entity, cancellationToken).ConfigureAwait(false))
            .Where(f => f.IsActive).OrderBy(f => f.SortOrder)];

    protected async Task<Dictionary<string, string?>> FieldValuesAsync(FieldEntity entity, long entityId, CancellationToken cancellationToken) =>
        CustomFieldsModel.FromValues(await customFields.ListValuesAsync(Tenant.TenantId, entity, entityId, cancellationToken).ConfigureAwait(false));

    /// <summary>Checks posted custom field values against their definitions and adds errors to the model state.</summary>
    protected IReadOnlyList<CustomFieldValue> ReadFields(IReadOnlyList<CustomFieldDefinition> definitions, Dictionary<string, string?> posted)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        ArgumentNullException.ThrowIfNull(posted);
        var values = new List<CustomFieldValue>();
        foreach (var definition in definitions)
        {
            var key = "Form.Fields[" + definition.FieldKey + "]";
            var raw = posted.GetValueOrDefault(definition.FieldKey)?.Trim();
            if (string.IsNullOrEmpty(raw) || (definition.DataType == FieldDataType.Boolean && raw == "false"))
            {
                if (definition.IsRequired && definition.DataType != FieldDataType.Boolean)
                {
                    AddError("FieldRequired", key);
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
                        AddError("FieldTooLong", key);
                    }

                    values.Add(new CustomFieldValue(definition.CustomFieldDefinitionId, Text: raw));
                    break;
                case FieldDataType.Number:
                    if (!decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var number)
                        && !decimal.TryParse(raw, NumberStyles.Number, CultureInfo.CurrentCulture, out number))
                    {
                        AddError("FieldNumber", key);
                    }
                    else if ((definition.MinValue is { } min && number < min) || (definition.MaxValue is { } max && number > max))
                    {
                        AddError("FieldRange", key);
                    }

                    values.Add(new CustomFieldValue(definition.CustomFieldDefinitionId, Number: number));
                    break;
                case FieldDataType.Date:
                    if (!DateOnly.TryParseExact(raw, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                    {
                        AddError("FieldDate", key);
                    }

                    values.Add(new CustomFieldValue(definition.CustomFieldDefinitionId, Date: date));
                    break;
                case FieldDataType.Boolean:
                    values.Add(new CustomFieldValue(definition.CustomFieldDefinitionId, Flag: raw == "true"));
                    break;
                case FieldDataType.Choice:
                    if (!definition.Options.Any(o => o.IsActive && o.OptionKey == raw))
                    {
                        AddError("FieldChoice", key);
                    }

                    values.Add(new CustomFieldValue(definition.CustomFieldDefinitionId, OptionKey: raw));
                    break;
            }
        }

        return values;
    }

    /// <summary>Saves values for a record that has just been confirmed to belong to this business.</summary>
    protected async Task SaveFieldsAsync(long entityId, IReadOnlyList<CustomFieldValue> values, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(values);
        foreach (var value in values)
        {
            await customFields.SetValueAsync(Tenant.TenantId, entityId, value, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Converts a local date and optional time range in <paramref name="timeZoneId"/> to UTC.</summary>
    protected static (DateTime StartUtc, DateTime EndUtc)? ToUtcRange(DateOnly? startDate, TimeOnly? startTime, DateOnly? endDate, TimeOnly? endTime, string timeZoneId)
    {
        if (startDate is not { } start || endDate is not { } end)
        {
            return null;
        }

        var startLocal = start.ToDateTime(startTime ?? TimeOnly.MinValue);
        var endLocal = endTime is { } t ? end.ToDateTime(t) : end.AddDays(1).ToDateTime(TimeOnly.MinValue);
        if (endLocal <= startLocal)
        {
            return null;
        }

        return (Domain.Management.ManagementRules.ToUtc(startLocal, timeZoneId), Domain.Management.ManagementRules.ToUtc(endLocal, timeZoneId));
    }
}
