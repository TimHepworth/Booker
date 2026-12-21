using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Booker.Application.Tenancy;
using Booker.Domain.Configuration;
using Microsoft.Extensions.Options;

namespace Booker.Application.Templates;

/// <summary>Codes of categories and industries that exist, for reference checks. Null skips those checks.</summary>
public sealed record TemplateReferenceData(IReadOnlySet<string> CategoryCodes, IReadOnlySet<string> IndustryCodes);

/// <summary>
/// Validates template JSON against schema 1.0 and every rule in TEMPLATE_SCHEMA §4. Runs before import and
/// again on a business's overrides, so an override can never produce a configuration a template could not.
/// </summary>
public sealed partial class TemplateValidator(IOptions<TenancyOptions> tenancy)
{
    public const int MaxKeyLength = 50;
    public const int MaxTermLength = 100;
    public const int MaxTextLength = 400;

    public static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false,
        AllowTrailingCommas = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        NumberHandling = JsonNumberHandling.Strict,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    private static readonly string[] DiaryOverridable = ["defaultView", "slotIntervalMinutes", "defaultDurationMinutes", "dayStartLocal", "dayEndLocal", "mobileDefaultView"];
    private static readonly string[] BookingRuleOverridable = ["minNoticeMinutes", "maxAdvanceDays", "cancellationNoticeMinutes", "defaultInitialStatus", "publicInitialStatus", "allowDoubleBookingByStaff"];
    private static readonly int[] SlotIntervals = [5, 10, 15, 20, 30, 60];

    private IReadOnlyList<string> Cultures => tenancy.Value.SupportedCultures.Count > 0 ? [.. tenancy.Value.SupportedCultures] : ["en-GB"];

    public TemplateValidationResult Validate(string json, TemplateReferenceData? references = null)
    {
        TemplateDocument? document;
        try
        {
            document = JsonSerializer.Deserialize<TemplateDocument>(json, SerializerOptions);
        }
        catch (JsonException ex)
        {
            return new TemplateValidationResult(null, [new TemplateValidationError(ex.Path ?? "$", "Schema.Invalid", ex.Message)]);
        }

        if (document is null)
        {
            return new TemplateValidationResult(null, [new TemplateValidationError("$", "Schema.Invalid", "Empty document.")]);
        }

        return new TemplateValidationResult(document, Validate(document, references));
    }

    public IReadOnlyList<TemplateValidationError> Validate(TemplateDocument document, TemplateReferenceData? references = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        var errors = new List<TemplateValidationError>();
        var context = new Context(document, errors);

        ValidateHeader(context, references);
        var enabled = ValidateCapabilities(context);
        var resourceTypes = ValidateResourceTypes(context);
        ValidateDiary(context, enabled);
        ValidateBookingRules(context);
        ValidateCapabilityReferences(context, enabled, resourceTypes);
        var services = ValidateServices(context, enabled, resourceTypes);
        var fields = ValidateFields(context);
        var statuses = ValidateStatuses(context, enabled);
        ValidatePublicBooking(context, enabled);
        ValidateDisplay(context, fields, services, statuses);
        ValidateTerminology(context, enabled, resourceTypes);
        ValidateTranslations(context, services, statuses);
        ValidateOverridable(context);
        return errors;
    }

    /// <summary>The effective parameters of an enabled capability: declared values plus defaults.</summary>
    public static IReadOnlyDictionary<string, JsonNode?> EffectiveParameters(CapabilityDefinition definition, JsonObject entry)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(entry);
        var result = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        foreach (var parameter in definition.Parameters)
        {
            result[parameter.Name] = entry.TryGetPropertyValue(parameter.Name, out var value)
                ? value?.DeepClone()
                : parameter.Default is null ? null : JsonSerializer.SerializeToNode(parameter.Default);
        }

        return result;
    }

    private static void ValidateHeader(Context c, TemplateReferenceData? references)
    {
        var d = c.Document;
        if (!SupportedSchema().IsMatch(d.SchemaVersion))
        {
            c.Add("$.schemaVersion", "Schema.UnsupportedVersion", d.SchemaVersion);
        }

        if (!TemplateCode().IsMatch(d.Template.Code) || d.Template.Code.Length > 100)
        {
            c.Add("$.template.code", "Template.CodeInvalid", d.Template.Code);
        }

        if (d.Template.Version < 1)
        {
            c.Add("$.template.version", "Template.VersionInvalid", d.Template.Version.ToString(CultureInfo.InvariantCulture));
        }

        if (references is not null && !references.CategoryCodes.Contains(d.Template.Category))
        {
            c.Add("$.template.category", "Template.CategoryUnknown", d.Template.Category);
        }

        CheckDuplicates(c, d.Template.Industries, "$.template.industries");
        for (var i = 0; i < d.Template.Industries.Count; i++)
        {
            var industry = d.Template.Industries[i];
            if (!PascalKey().IsMatch(industry))
            {
                c.Add($"$.template.industries[{i}]", "Key.Invalid", industry);
            }
            else if (references is not null && !references.IndustryCodes.Contains(industry))
            {
                c.Add($"$.template.industries[{i}]", "Template.IndustryUnknown", industry);
            }
        }
    }

    private static Dictionary<string, IReadOnlyDictionary<string, JsonNode?>> ValidateCapabilities(Context c)
    {
        var enabled = new Dictionary<string, IReadOnlyDictionary<string, JsonNode?>>(StringComparer.Ordinal);
        foreach (var (code, entry) in c.Document.Capabilities)
        {
            var path = $"$.capabilities.{code}";
            var definition = CapabilityCatalog.Find(code);
            if (definition is null)
            {
                c.Add(path, "Capability.Unknown", code);
                continue;
            }

            if (!entry.TryGetPropertyValue("enabled", out var enabledNode) || enabledNode is not JsonValue enabledValue || !enabledValue.TryGetValue<bool>(out var isEnabled))
            {
                c.Add(path + ".enabled", "Capability.EnabledRequired");
                continue;
            }

            foreach (var (name, value) in entry)
            {
                if (name == "enabled")
                {
                    continue;
                }

                var parameter = definition.Find(name);
                if (parameter is null)
                {
                    c.Add($"{path}.{name}", "Capability.ParameterUnknown", name);
                    continue;
                }

                ValidateParameter(c, $"{path}.{name}", parameter, value);
            }

            if (!isEnabled)
            {
                continue;
            }

            foreach (var required in definition.Parameters.Where(p => p.Required && !entry.ContainsKey(p.Name)))
            {
                c.Add($"{path}.{required.Name}", "Capability.ParameterRequired", required.Name);
            }

            enabled[code] = EffectiveParameters(definition, entry);
        }

        // Cross-parameter rules.
        if (enabled.TryGetValue("VariableDuration", out var variable)
            && Int(variable, "minMinutes") is { } min && Int(variable, "maxMinutes") is { } max && Int(variable, "stepMinutes") is { } step)
        {
            if (min > max)
            {
                c.Add("$.capabilities.VariableDuration", "Capability.RangeInvalid", $"{min} > {max}");
            }
            else if ((max - min) % step != 0)
            {
                c.Add("$.capabilities.VariableDuration.stepMinutes", "Capability.StepInvalid", step.ToString(CultureInfo.InvariantCulture));
            }
        }

        if (enabled.TryGetValue("GroupSessions", out var group)
            && Int(group, "defaultCapacity") is { } defaultCapacity && Int(group, "maxCapacity") is { } maxCapacity && defaultCapacity > maxCapacity)
        {
            c.Add("$.capabilities.GroupSessions.defaultCapacity", "Capability.RangeInvalid", $"{defaultCapacity} > {maxCapacity}");
        }

        if (enabled.TryGetValue("StaffAllocation", out var staff) && Text(staff, "mode") == "None")
        {
            enabled.Remove("StaffAllocation"); // "None" means no staff requirement: treated as disabled by other rules.
            enabled["StaffAllocation:None"] = staff;
        }

        return enabled;
    }

    private static void ValidateParameter(Context c, string path, CapabilityParameter parameter, JsonNode? value)
    {
        if (value is null)
        {
            if (!parameter.Nullable)
            {
                c.Add(path, "Capability.ParameterInvalid", "null");
            }

            return;
        }

        var valid = parameter.Kind switch
        {
            ParameterKind.Boolean => value is JsonValue v && v.TryGetValue<bool>(out _),
            ParameterKind.WholeNumber => value is JsonValue v && v.TryGetValue<int>(out var i)
                                     && (parameter.Minimum is null || i >= parameter.Minimum) && (parameter.Maximum is null || i <= parameter.Maximum),
            ParameterKind.Amount => value is JsonValue v && v.TryGetValue<decimal>(out var m) && m >= 0,
            ParameterKind.Text => value is JsonValue v && v.TryGetValue<string>(out var s) && PascalKey().IsMatch(s),
            ParameterKind.Choice => value is JsonValue v && v.TryGetValue<string>(out var s) && parameter.AllowedValues!.Contains(s),
            ParameterKind.ChoiceList => value is JsonArray a && a.All(x => x is JsonValue xv && xv.TryGetValue<string>(out var s) && parameter.AllowedValues!.Contains(s))
                                        && a.Select(x => x!.GetValue<string>()).Distinct(StringComparer.Ordinal).Count() == a.Count,
            ParameterKind.TextList => value is JsonArray a && a.All(x => x is JsonValue xv && xv.TryGetValue<string>(out var s) && s.Length is > 0 and <= MaxKeyLength),
            _ => false,
        };

        if (!valid)
        {
            c.Add(path, "Capability.ParameterInvalid", value.ToJsonString());
        }
    }

    private static HashSet<string> ValidateResourceTypes(Context c)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < c.Document.ResourceTypes.Count; i++)
        {
            var type = c.Document.ResourceTypes[i];
            var path = $"$.resourceTypes[{i}]";
            CheckKey(c, path + ".key", type.Key);
            if (!keys.Add(type.Key))
            {
                c.Add(path + ".key", "Key.Duplicate", type.Key);
            }

            if (type.DefaultCapacity is < 1 or > 1000)
            {
                c.Add(path + ".defaultCapacity", "Value.OutOfRange", type.DefaultCapacity.ToString(CultureInfo.InvariantCulture));
            }
        }

        return keys;
    }

    private static void ValidateDiary(Context c, Dictionary<string, IReadOnlyDictionary<string, JsonNode?>> enabled)
    {
        var diary = c.Document.Diary;
        if (!SlotIntervals.Contains(diary.SlotIntervalMinutes))
        {
            c.Add("$.diary.slotIntervalMinutes", "Diary.SlotInvalid", diary.SlotIntervalMinutes.ToString(CultureInfo.InvariantCulture));
        }

        if (diary.DefaultDurationMinutes is < 5 or > 1440)
        {
            c.Add("$.diary.defaultDurationMinutes", "Value.OutOfRange", diary.DefaultDurationMinutes.ToString(CultureInfo.InvariantCulture));
        }
        else if (SlotIntervals.Contains(diary.SlotIntervalMinutes) && diary.DefaultDurationMinutes % diary.SlotIntervalMinutes != 0)
        {
            c.Add("$.diary.defaultDurationMinutes", "Diary.DurationNotMultipleOfSlot", diary.DefaultDurationMinutes.ToString(CultureInfo.InvariantCulture));
        }

        var start = ParseTime(c, "$.diary.dayStartLocal", diary.DayStartLocal);
        var end = ParseTime(c, "$.diary.dayEndLocal", diary.DayEndLocal);
        if (start is not null && end is not null && end <= start)
        {
            c.Add("$.diary.dayEndLocal", "Diary.DayRangeInvalid", $"{diary.DayStartLocal}-{diary.DayEndLocal}");
        }

        if (diary.MobileDefaultView is not (DiaryView.Agenda or DiaryView.Day))
        {
            c.Add("$.diary.mobileDefaultView", "Diary.MobileViewInvalid", diary.MobileDefaultView.ToString());
        }

        switch (diary.ColumnType)
        {
            case DiaryColumnType.Staff when !enabled.ContainsKey("StaffAllocation"):
                c.Add("$.diary.columnType", "Diary.ColumnRequiresCapability", "StaffAllocation");
                break;
            case DiaryColumnType.Resource when !enabled.ContainsKey("ResourceAllocation"):
                c.Add("$.diary.columnType", "Diary.ColumnRequiresCapability", "ResourceAllocation");
                break;
        }

        if (enabled.TryGetValue("VariableDuration", out var variable)
            && Int(variable, "minMinutes") is { } min && Int(variable, "maxMinutes") is { } max
            && (diary.DefaultDurationMinutes < min || diary.DefaultDurationMinutes > max))
        {
            c.Add("$.diary.defaultDurationMinutes", "Diary.DurationOutsideVariableRange", $"{min}-{max}");
        }
    }

    private static void ValidateBookingRules(Context c)
    {
        var rules = c.Document.BookingRules;
        Range(c, "$.bookingRules.minNoticeMinutes", rules.MinNoticeMinutes, 0, 525_600);
        Range(c, "$.bookingRules.maxAdvanceDays", rules.MaxAdvanceDays, 1, 1095);
        Range(c, "$.bookingRules.cancellationNoticeMinutes", rules.CancellationNoticeMinutes, 0, 525_600);
    }

    private static void ValidateCapabilityReferences(Context c, Dictionary<string, IReadOnlyDictionary<string, JsonNode?>> enabled, HashSet<string> resourceTypes)
    {
        if (enabled.TryGetValue("ResourceAllocation", out var resource) && resource["resourceTypeKeys"] is JsonArray keys)
        {
            for (var i = 0; i < keys.Count; i++)
            {
                var key = keys[i]!.GetValue<string>();
                if (!resourceTypes.Contains(key))
                {
                    c.Add($"$.capabilities.ResourceAllocation.resourceTypeKeys[{i}]", "Reference.ResourceTypeUnknown", key);
                }
            }
        }

        if (enabled.TryGetValue("ResourceAllocation", out _) && resourceTypes.Count == 0)
        {
            c.Add("$.resourceTypes", "ResourceTypes.Required");
        }
    }

    private static HashSet<string> ValidateServices(Context c, Dictionary<string, IReadOnlyDictionary<string, JsonNode?>> enabled, HashSet<string> resourceTypes)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < c.Document.DefaultServices.Count; i++)
        {
            var service = c.Document.DefaultServices[i];
            var path = $"$.defaultServices[{i}]";
            CheckKey(c, path + ".key", service.Key);
            if (!keys.Add(service.Key))
            {
                c.Add(path + ".key", "Key.Duplicate", service.Key);
            }

            Range(c, path + ".durationMinutes", service.DurationMinutes, 5, 1440);
            Range(c, path + ".preparationMinutes", service.PreparationMinutes, 0, 240);
            Range(c, path + ".cleanupMinutes", service.CleanupMinutes, 0, 240);
            Range(c, path + ".capacity", service.Capacity, 1, 1000);
            if (service.Price is < 0)
            {
                c.Add(path + ".price", "Value.OutOfRange", service.Price.Value.ToString(CultureInfo.InvariantCulture));
            }

            if (service.PricingMode == PricingMode.PerHour && !enabled.ContainsKey("TimeBasedPricing"))
            {
                c.Add(path + ".pricingMode", "Service.PricingRequiresCapability", "TimeBasedPricing");
            }

            if (service.Capacity > 1 && !enabled.ContainsKey("GroupSessions"))
            {
                c.Add(path + ".capacity", "Service.CapacityRequiresCapability", "GroupSessions");
            }

            for (var r = 0; r < service.Requirements.Count; r++)
            {
                var requirement = service.Requirements[r];
                var requirementPath = $"{path}.requirements[{r}]";
                Range(c, requirementPath + ".quantity", requirement.Quantity, 1, 10);
                if (requirement.Kind == RequirementKind.Resource)
                {
                    if (!enabled.ContainsKey("ResourceAllocation"))
                    {
                        c.Add(requirementPath, "Service.RequirementRequiresCapability", "ResourceAllocation");
                    }

                    if (requirement.ResourceTypeKey is null || !resourceTypes.Contains(requirement.ResourceTypeKey))
                    {
                        c.Add(requirementPath + ".resourceTypeKey", "Reference.ResourceTypeUnknown", requirement.ResourceTypeKey);
                    }
                }
                else
                {
                    if (requirement.ResourceTypeKey is not null)
                    {
                        c.Add(requirementPath + ".resourceTypeKey", "Service.ResourceTypeNotAllowed", requirement.ResourceTypeKey);
                    }

                    if (!enabled.ContainsKey("StaffAllocation"))
                    {
                        c.Add(requirementPath, "Service.RequirementRequiresCapability", "StaffAllocation");
                    }
                }
            }
        }

        return keys;
    }

    private static HashSet<string> ValidateFields(Context c)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var attendeeFields = 0;
        for (var i = 0; i < c.Document.Fields.Count; i++)
        {
            var field = c.Document.Fields[i];
            var path = $"$.fields[{i}]";
            CheckKey(c, path + ".key", field.Key);
            if (!keys.Add($"{field.Entity}:{field.Key}"))
            {
                c.Add(path + ".key", "Key.Duplicate", field.Key);
            }

            var isText = field.Type is FieldDataType.Text or FieldDataType.MultilineText;
            if (field.MaxLength is not null && (!isText || field.MaxLength is < 1 or > 4000))
            {
                c.Add(path + ".maxLength", "Field.MaxLengthInvalid", field.MaxLength.Value.ToString(CultureInfo.InvariantCulture));
            }

            if ((field.Min is not null || field.Max is not null) && field.Type != FieldDataType.Number)
            {
                c.Add(path, "Field.RangeNotAllowed", field.Type.ToString());
            }
            else if (field.Min is not null && field.Max is not null && field.Min > field.Max)
            {
                c.Add(path + ".min", "Field.RangeInvalid", $"{field.Min} > {field.Max}");
            }

            if (field.Type == FieldDataType.Choice)
            {
                if (field.Options.Count == 0)
                {
                    c.Add(path + ".options", "Field.OptionsRequired");
                }

                CheckDuplicates(c, field.Options, path + ".options");
                for (var o = 0; o < field.Options.Count; o++)
                {
                    CheckKey(c, $"{path}.options[{o}]", field.Options[o]);
                }
            }
            else if (field.Options.Count > 0)
            {
                c.Add(path + ".options", "Field.OptionsNotAllowed", field.Type.ToString());
            }

            if (field.CountsAsAttendees)
            {
                attendeeFields++;
                if (field.Type != FieldDataType.Number || field.Entity != FieldEntity.Appointment)
                {
                    c.Add(path + ".countsAsAttendees", "Field.CountsAsAttendeesInvalid", $"{field.Entity}/{field.Type}");
                }
            }
        }

        if (attendeeFields > 1)
        {
            c.Add("$.fields", "Field.CountsAsAttendeesDuplicate", attendeeFields.ToString(CultureInfo.InvariantCulture));
        }

        return keys;
    }

    private static HashSet<string> ValidateStatuses(Context c, Dictionary<string, IReadOnlyDictionary<string, JsonNode?>> enabled)
    {
        var codes = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < c.Document.Statuses.Count; i++)
        {
            var status = c.Document.Statuses[i];
            var path = $"$.statuses[{i}]";
            CheckKey(c, path + ".code", status.Code);
            if (!codes.Add(status.Code) || ConfigurationConstants.BaseStatuses.Contains(status.Code))
            {
                c.Add(path + ".code", "Key.Duplicate", status.Code);
            }

            if (!ConfigurationConstants.BaseStatuses.Contains(status.BaseStatus))
            {
                c.Add(path + ".baseStatus", "Status.BaseStatusUnknown", status.BaseStatus);
            }

            if (!ConfigurationConstants.PaletteKeys.Contains(status.ColourKey))
            {
                c.Add(path + ".colourKey", "Colour.NotPaletteKey", status.ColourKey);
            }
        }

        if (codes.Count > 0 && !enabled.ContainsKey("JobStages"))
        {
            c.Add("$.statuses", "Status.RequiresCapability", "JobStages");
        }

        return codes;
    }

    private static void ValidatePublicBooking(Context c, Dictionary<string, IReadOnlyDictionary<string, JsonNode?>> enabled)
    {
        var steps = c.Document.PublicBooking.Steps;
        if (steps.Distinct().Count() != steps.Count)
        {
            c.Add("$.publicBooking.steps", "PublicBooking.StepDuplicate");
        }

        foreach (var mandatory in new[] { PublicBookingStep.Details, PublicBookingStep.Review })
        {
            if (!steps.Contains(mandatory))
            {
                c.Add("$.publicBooking.steps", "PublicBooking.StepMissing", mandatory.ToString());
            }
        }

        if (steps.Contains(PublicBookingStep.Payment))
        {
            c.Add("$.publicBooking.steps", "PublicBooking.PaymentIsAutomatic");
        }

        if (steps.Contains(PublicBookingStep.Date) && steps.Contains(PublicBookingStep.DateTime))
        {
            c.Add("$.publicBooking.steps", "PublicBooking.DateStepsConflict");
        }

        if (!steps.Contains(PublicBookingStep.Date) && !steps.Contains(PublicBookingStep.DateTime))
        {
            c.Add("$.publicBooking.steps", "PublicBooking.StepMissing", nameof(PublicBookingStep.DateTime));
        }

        var requires = new Dictionary<PublicBookingStep, string>
        {
            [PublicBookingStep.Class] = "GroupSessions",
            [PublicBookingStep.Participants] = "GroupSessions",
            [PublicBookingStep.Resource] = "ResourceAllocation",
            [PublicBookingStep.Staff] = "StaffAllocation",
            [PublicBookingStep.Duration] = "VariableDuration",
            [PublicBookingStep.Recipient] = "ServiceRecipients",
        };
        foreach (var step in steps)
        {
            if (requires.TryGetValue(step, out var capability) && !enabled.ContainsKey(capability))
            {
                c.Add("$.publicBooking.steps", "PublicBooking.StepRequiresCapability", $"{step}:{capability}");
            }
        }

        // Review must come last (Payment is appended after it automatically).
        if (steps.Count > 0 && steps[^1] != PublicBookingStep.Review)
        {
            c.Add("$.publicBooking.steps", "PublicBooking.ReviewMustBeLast");
        }
    }

    private static void ValidateDisplay(Context c, HashSet<string> fields, HashSet<string> services, HashSet<string> statuses)
    {
        var display = c.Document.Display;
        foreach (var (list, name) in new[] { (display.AppointmentLabel, "appointmentLabel"), (display.TooltipFields, "tooltipFields") })
        {
            for (var i = 0; i < list.Count; i++)
            {
                var token = list[i];
                var path = $"$.display.{name}[{i}]";
                if (token.StartsWith("field:", StringComparison.Ordinal))
                {
                    if (!fields.Contains($"{FieldEntity.Appointment}:{token[6..]}") && !fields.Contains($"{FieldEntity.Customer}:{token[6..]}"))
                    {
                        c.Add(path, "Reference.FieldUnknown", token);
                    }
                }
                else if (token is not ("customer" or "service" or "resource" or "staff" or "status"))
                {
                    c.Add(path, "Display.TokenInvalid", token);
                }
            }
        }

        foreach (var (key, colour) in display.Palette)
        {
            if (!services.Contains(key) && !statuses.Contains(key) && !ConfigurationConstants.BaseStatuses.Contains(key))
            {
                c.Add($"$.display.palette.{key}", "Reference.PaletteTargetUnknown", key);
            }

            if (!ConfigurationConstants.PaletteKeys.Contains(colour))
            {
                c.Add($"$.display.palette.{key}", "Colour.NotPaletteKey", colour);
            }
        }
    }

    private void ValidateTerminology(Context c, Dictionary<string, IReadOnlyDictionary<string, JsonNode?>> enabled, HashSet<string> resourceTypes)
    {
        var required = new List<string>(ConfigurationConstants.AlwaysRequiredTerms);
        if (enabled.ContainsKey("ResourceAllocation"))
        {
            required.Add("Term.Resource");
        }

        if (enabled.ContainsKey("GroupSessions"))
        {
            required.Add("Term.Session");
        }

        if (enabled.ContainsKey("ServiceRecipients"))
        {
            required.Add("Term.Recipient");
        }

        required.AddRange(resourceTypes.Select(k => "Term.ResourceType." + k));

        foreach (var culture in c.Document.Terminology.Keys.Where(k => !Cultures.Contains(k)))
        {
            c.Add($"$.terminology.{culture}", "Culture.Unsupported", culture);
        }

        foreach (var culture in Cultures)
        {
            if (!c.Document.Terminology.TryGetValue(culture, out var terms))
            {
                c.Add("$.terminology", "Terminology.CultureMissing", culture);
                continue;
            }

            foreach (var key in required.Where(k => !terms.ContainsKey(k)))
            {
                c.Add($"$.terminology.{culture}", "Terminology.KeyMissing", key);
            }

            foreach (var (key, forms) in terms)
            {
                var path = $"$.terminology.{culture}.{key}";
                if (!TermKey().IsMatch(key))
                {
                    c.Add(path, "Terminology.KeyInvalid", key);
                }

                if (forms.Length != 2 || forms.Any(f => string.IsNullOrWhiteSpace(f) || f.Length > MaxTermLength))
                {
                    c.Add(path, "Terminology.FormsInvalid", string.Join("|", forms));
                }
            }
        }
    }

    private void ValidateTranslations(Context c, HashSet<string> services, HashSet<string> statuses)
    {
        var required = new List<string> { "Template.Name" };
        required.AddRange(services.Select(s => $"Service.{s}.Name"));
        required.AddRange(statuses.Select(s => $"Status.{s}.Name"));
        foreach (var field in c.Document.Fields)
        {
            required.Add($"Field.{field.Key}.Label");
            required.AddRange(field.Options.Select(o => $"Field.{field.Key}.Option.{o}.Label"));
        }

        foreach (var culture in c.Document.Translations.Keys.Where(k => !Cultures.Contains(k)))
        {
            c.Add($"$.translations.{culture}", "Culture.Unsupported", culture);
        }

        foreach (var culture in Cultures)
        {
            if (!c.Document.Translations.TryGetValue(culture, out var texts))
            {
                c.Add("$.translations", "Translations.CultureMissing", culture);
                continue;
            }

            foreach (var key in required.Where(k => !texts.ContainsKey(k)))
            {
                c.Add($"$.translations.{culture}", "Translations.KeyMissing", key);
            }

            foreach (var (key, text) in texts)
            {
                var path = $"$.translations.{culture}.{key}";
                if (!TextKey().IsMatch(key) || key.Length > 200)
                {
                    c.Add(path, "Translations.KeyInvalid", key);
                }

                if (string.IsNullOrWhiteSpace(text) || text.Length > MaxTextLength)
                {
                    c.Add(path, "Translations.TextInvalid");
                }
            }
        }
    }

    private static void ValidateOverridable(Context c)
    {
        CheckDuplicates(c, c.Document.Overridable, "$.overridable");
        for (var i = 0; i < c.Document.Overridable.Count; i++)
        {
            var path = c.Document.Overridable[i];
            if (!IsOverridablePathValid(c.Document, path))
            {
                c.Add($"$.overridable[{i}]", "Overridable.PathInvalid", path);
            }
        }
    }

    /// <summary>Paths a template may declare overridable. The diary column type and structural lists never are.</summary>
    public static bool IsOverridablePathValid(TemplateDocument document, string path)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(path);
        var parts = path.Split('.');
        return parts switch
        {
            ["terminology", "*"] => true,
            ["diary", var p] => DiaryOverridable.Contains(p),
            ["bookingRules", var p] => BookingRuleOverridable.Contains(p),
            ["capabilities", var code, var p] => document.Capabilities.ContainsKey(code)
                                                  && CapabilityCatalog.Find(code) is { } definition
                                                  && (p == "enabled" || definition.Find(p) is not null),
            _ => false,
        };
    }

    private static void CheckKey(Context c, string path, string key)
    {
        if (!PascalKey().IsMatch(key))
        {
            c.Add(path, "Key.Invalid", key);
        }
    }

    private static void CheckDuplicates(Context c, IEnumerable<string> values, string path)
    {
        foreach (var duplicate in values.GroupBy(v => v, StringComparer.Ordinal).Where(g => g.Count() > 1))
        {
            c.Add(path, "Key.Duplicate", duplicate.Key);
        }
    }

    private static void Range(Context c, string path, int value, int min, int max)
    {
        if (value < min || value > max)
        {
            c.Add(path, "Value.OutOfRange", value.ToString(CultureInfo.InvariantCulture));
        }
    }

    private static TimeOnly? ParseTime(Context c, string path, string value)
    {
        if (TimeOnly.TryParseExact(value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
        {
            return time;
        }

        c.Add(path, "Diary.TimeInvalid", value);
        return null;
    }

    private static int? Int(IReadOnlyDictionary<string, JsonNode?> parameters, string name) =>
        parameters.TryGetValue(name, out var node) && node is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;

    private static string? Text(IReadOnlyDictionary<string, JsonNode?> parameters, string name) =>
        parameters.TryGetValue(name, out var node) && node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    [GeneratedRegex(@"^1\.\d+$")]
    private static partial Regex SupportedSchema();

    [GeneratedRegex(@"^[a-z0-9]+(\.[a-z0-9-]+)+$")]
    private static partial Regex TemplateCode();

    [GeneratedRegex(@"^[A-Z][A-Za-z0-9]{0,49}$")]
    private static partial Regex PascalKey();

    /// <summary>Whether <paramref name="key"/> is a term key such as Term.Customer or Term.ResourceType.Chair.</summary>
    public static bool IsTermKey(string key) => key is { Length: <= 100 } && TermKey().IsMatch(key);

    [GeneratedRegex(@"^Term(\.[A-Z][A-Za-z0-9]*)+$")]
    private static partial Regex TermKey();

    [GeneratedRegex(@"^[A-Z][A-Za-z0-9]*(\.[A-Za-z0-9]+)+$")]
    private static partial Regex TextKey();

    private sealed class Context(TemplateDocument document, List<TemplateValidationError> errors)
    {
        public TemplateDocument Document { get; } = document;

        public void Add(string path, string code, string? detail = null) => errors.Add(new TemplateValidationError(path, code, detail));
    }
}
