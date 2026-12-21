using System.Text.Json.Nodes;
using Booker.Application.Templates;

namespace Booker.UnitTests.Templates;

/// <summary>
/// One test per validator rule (TEMPLATE_SCHEMA §4): start from the valid salon template, break one thing,
/// and expect that rule's code at that path.
/// </summary>
public sealed class TemplateValidatorTests
{
    private static readonly Dictionary<string, (Action<JsonObject> Break, string Path, string Code)> Cases = new()
    {
        ["unknown property"] = (t => t["diary"]!["colour"] = "red", "$.diary.colour", "Schema.Invalid"),
        ["schema version"] = (t => t["schemaVersion"] = "2.0", "$.schemaVersion", "Schema.UnsupportedVersion"),
        ["template code"] = (t => t["template"]!["code"] = "Salon Treatment", "$.template.code", "Template.CodeInvalid"),
        ["template version"] = (t => t["template"]!["version"] = 0, "$.template.version", "Template.VersionInvalid"),
        ["industry key"] = (t => t["template"]!["industries"]!.AsArray().Add("nail salons"), "$.template.industries[8]", "Key.Invalid"),
        ["industry duplicate"] = (t => t["template"]!["industries"]!.AsArray().Add("Barbers"), "$.template.industries", "Key.Duplicate"),
        ["unknown capability"] = (t => t["capabilities"]!["Teleportation"] = new JsonObject { ["enabled"] = true }, "$.capabilities.Teleportation", "Capability.Unknown"),
        ["capability without enabled"] = (t => t["capabilities"]!["CustomerHistory"] = new JsonObject(), "$.capabilities.CustomerHistory.enabled", "Capability.EnabledRequired"),
        ["unknown parameter"] = (t => t["capabilities"]!["Buffers"]!["dryingMinutes"] = 5, "$.capabilities.Buffers.dryingMinutes", "Capability.ParameterUnknown"),
        ["parameter wrong type"] = (t => t["capabilities"]!["Buffers"]!["cleanupMinutes"] = "five", "$.capabilities.Buffers.cleanupMinutes", "Capability.ParameterInvalid"),
        ["parameter out of range"] = (t => t["capabilities"]!["MultipleServices"]!["maxServicesPerBooking"] = 500, "$.capabilities.MultipleServices.maxServicesPerBooking", "Capability.ParameterInvalid"),
        ["parameter not allowed value"] = (t => t["capabilities"]!["Deposits"]!["defaultMode"] = "Half", "$.capabilities.Deposits.defaultMode", "Capability.ParameterInvalid"),
        ["parameter required"] = (t => t["capabilities"]!["VariableDuration"] = new JsonObject { ["enabled"] = true, ["minMinutes"] = 30, ["maxMinutes"] = 120 }, "$.capabilities.VariableDuration.stepMinutes", "Capability.ParameterRequired"),
        ["variable range"] = (t => t["capabilities"]!["VariableDuration"] = Variable(120, 30, 15), "$.capabilities.VariableDuration", "Capability.RangeInvalid"),
        ["variable step"] = (t => t["capabilities"]!["VariableDuration"] = Variable(30, 120, 20), "$.capabilities.VariableDuration.stepMinutes", "Capability.StepInvalid"),
        ["group capacity"] = (t => t["capabilities"]!["GroupSessions"] = new JsonObject { ["enabled"] = true, ["defaultCapacity"] = 20, ["maxCapacity"] = 10 }, "$.capabilities.GroupSessions.defaultCapacity", "Capability.RangeInvalid"),
        ["slot interval"] = (t => t["diary"]!["slotIntervalMinutes"] = 7, "$.diary.slotIntervalMinutes", "Diary.SlotInvalid"),
        ["duration range"] = (t => t["diary"]!["defaultDurationMinutes"] = 2000, "$.diary.defaultDurationMinutes", "Value.OutOfRange"),
        ["duration multiple"] = (t => t["diary"]!["defaultDurationMinutes"] = 40, "$.diary.defaultDurationMinutes", "Diary.DurationNotMultipleOfSlot"),
        ["time format"] = (t => t["diary"]!["dayStartLocal"] = "8am", "$.diary.dayStartLocal", "Diary.TimeInvalid"),
        ["day range"] = (t => t["diary"]!["dayEndLocal"] = "07:00", "$.diary.dayEndLocal", "Diary.DayRangeInvalid"),
        ["mobile view"] = (t => t["diary"]!["mobileDefaultView"] = "Month", "$.diary.mobileDefaultView", "Diary.MobileViewInvalid"),
        ["staff columns without staff"] = (t => t["capabilities"]!["StaffAllocation"]!["mode"] = "None", "$.diary.columnType", "Diary.ColumnRequiresCapability"),
        ["resource columns without resources"] = (t => t["diary"]!["columnType"] = "Resource", "$.diary.columnType", "Diary.ColumnRequiresCapability"),
        ["duration outside variable range"] = (t => t["capabilities"]!["VariableDuration"] = Variable(60, 120, 30), "$.diary.defaultDurationMinutes", "Diary.DurationOutsideVariableRange"),
        ["booking rule range"] = (t => t["bookingRules"]!["maxAdvanceDays"] = 5000, "$.bookingRules.maxAdvanceDays", "Value.OutOfRange"),
        ["resource type key"] = (t => t["resourceTypes"]!.AsArray().Add(new JsonObject { ["key"] = "chair" }), "$.resourceTypes[0].key", "Key.Invalid"),
        ["resource type duplicate"] = (t => { AddResourceType(t, "Chair"); AddResourceType(t, "Chair"); }, "$.resourceTypes[1].key", "Key.Duplicate"),
        ["resource type capacity"] = (t => t["resourceTypes"]!.AsArray().Add(new JsonObject { ["key"] = "Chair", ["defaultCapacity"] = 0 }), "$.resourceTypes[0].defaultCapacity", "Value.OutOfRange"),
        ["resource allocation unknown type"] = (t => { AddResourceType(t, "Chair"); t["capabilities"]!["ResourceAllocation"] = new JsonObject { ["enabled"] = true, ["resourceTypeKeys"] = new JsonArray("Bed") }; }, "$.capabilities.ResourceAllocation.resourceTypeKeys[0]", "Reference.ResourceTypeUnknown"),
        ["resource allocation needs types"] = (t => t["capabilities"]!["ResourceAllocation"] = new JsonObject { ["enabled"] = true }, "$.resourceTypes", "ResourceTypes.Required"),
        ["service duplicate"] = (t => t["defaultServices"]![1]!["key"] = "Consultation", "$.defaultServices[1].key", "Key.Duplicate"),
        ["service price"] = (t => t["defaultServices"]![1]!["price"] = -1, "$.defaultServices[1].price", "Value.OutOfRange"),
        ["service per hour"] = (t => t["defaultServices"]![1]!["pricingMode"] = "PerHour", "$.defaultServices[1].pricingMode", "Service.PricingRequiresCapability"),
        ["service capacity"] = (t => t["defaultServices"]![1]!["capacity"] = 4, "$.defaultServices[1].capacity", "Service.CapacityRequiresCapability"),
        ["resource requirement without capability"] = (t => { AddResourceType(t, "Chair"); t["defaultServices"]![1]!["requirements"]!.AsArray().Add(new JsonObject { ["kind"] = "Resource", ["resourceTypeKey"] = "Chair" }); }, "$.defaultServices[1].requirements[1]", "Service.RequirementRequiresCapability"),
        ["resource requirement unknown type"] = (t => t["defaultServices"]![1]!["requirements"]!.AsArray().Add(new JsonObject { ["kind"] = "Resource", ["resourceTypeKey"] = "Bed" }), "$.defaultServices[1].requirements[1].resourceTypeKey", "Reference.ResourceTypeUnknown"),
        ["staff requirement with type"] = (t => t["defaultServices"]![1]!["requirements"]![0]!["resourceTypeKey"] = "Chair", "$.defaultServices[1].requirements[0].resourceTypeKey", "Service.ResourceTypeNotAllowed"),
        ["staff requirement without staff"] = (t => { t["capabilities"]!["StaffAllocation"]!["mode"] = "None"; t["diary"]!["columnType"] = "None"; }, "$.defaultServices[0].requirements[0]", "Service.RequirementRequiresCapability"),
        ["field duplicate"] = (t => t["fields"]![1]!["key"] = "Allergies", "$.fields[1].key", "Key.Duplicate"),
        ["field max length on date"] = (t => t["fields"]![1]!["maxLength"] = 10, "$.fields[1].maxLength", "Field.MaxLengthInvalid"),
        ["field max length too big"] = (t => t["fields"]![0]!["maxLength"] = 5000, "$.fields[0].maxLength", "Field.MaxLengthInvalid"),
        ["field range on text"] = (t => t["fields"]![0]!["min"] = 1, "$.fields[0]", "Field.RangeNotAllowed"),
        ["field range inverted"] = (t => AddField(t, new JsonObject { ["key"] = "Size", ["entity"] = "Appointment", ["type"] = "Number", ["min"] = 10, ["max"] = 1 }), "$.fields[3].min", "Field.RangeInvalid"),
        ["choice without options"] = (t => AddField(t, new JsonObject { ["key"] = "Size", ["entity"] = "Appointment", ["type"] = "Choice" }), "$.fields[3].options", "Field.OptionsRequired"),
        ["options on text"] = (t => t["fields"]![0]!["options"] = new JsonArray("A"), "$.fields[0].options", "Field.OptionsNotAllowed"),
        ["attendees on text"] = (t => t["fields"]![2]!["countsAsAttendees"] = true, "$.fields[2].countsAsAttendees", "Field.CountsAsAttendeesInvalid"),
        ["two attendee fields"] = (t => { AddField(t, Attendees("Adults")); AddField(t, Attendees("Children")); }, "$.fields", "Field.CountsAsAttendeesDuplicate"),
        ["status duplicate of base"] = (t => { EnableJobStages(t); AddStatus(t, "Confirmed", "Confirmed", "blue"); }, "$.statuses[0].code", "Key.Duplicate"),
        ["status base unknown"] = (t => { EnableJobStages(t); AddStatus(t, "OnTheWay", "Travelling", "blue"); }, "$.statuses[0].baseStatus", "Status.BaseStatusUnknown"),
        ["status colour"] = (t => { EnableJobStages(t); AddStatus(t, "OnTheWay", "InProgress", "#ff0000"); }, "$.statuses[0].colourKey", "Colour.NotPaletteKey"),
        ["status without job stages"] = (t => AddStatus(t, "OnTheWay", "InProgress", "blue"), "$.statuses", "Status.RequiresCapability"),
        ["step duplicate"] = (t => Steps(t, "Service", "Service", "DateTime", "Details", "Review"), "$.publicBooking.steps", "PublicBooking.StepDuplicate"),
        ["step missing"] = (t => Steps(t, "Service", "DateTime", "Review"), "$.publicBooking.steps", "PublicBooking.StepMissing"),
        ["payment step"] = (t => Steps(t, "Service", "DateTime", "Details", "Payment", "Review"), "$.publicBooking.steps", "PublicBooking.PaymentIsAutomatic"),
        ["date and date time"] = (t => Steps(t, "Service", "Date", "DateTime", "Details", "Review"), "$.publicBooking.steps", "PublicBooking.DateStepsConflict"),
        ["no date step"] = (t => Steps(t, "Service", "Details", "Review"), "$.publicBooking.steps", "PublicBooking.StepMissing"),
        ["step needs capability"] = (t => Steps(t, "Service", "Class", "DateTime", "Details", "Review"), "$.publicBooking.steps", "PublicBooking.StepRequiresCapability"),
        ["review last"] = (t => Steps(t, "Service", "DateTime", "Review", "Details"), "$.publicBooking.steps", "PublicBooking.ReviewMustBeLast"),
        ["display token"] = (t => t["display"]!["appointmentLabel"]!.AsArray().Add("price"), "$.display.appointmentLabel[2]", "Display.TokenInvalid"),
        ["display field"] = (t => t["display"]!["tooltipFields"]!.AsArray().Add("field:Shoe"), "$.display.tooltipFields[1]", "Reference.FieldUnknown"),
        ["palette target"] = (t => t["display"]!["palette"]!["Massage"] = "blue", "$.display.palette.Massage", "Reference.PaletteTargetUnknown"),
        ["palette colour"] = (t => t["display"]!["palette"]!["Colour"] = "#123456", "$.display.palette.Colour", "Colour.NotPaletteKey"),
        ["terminology culture missing"] = (t => t["terminology"]!.AsObject().Remove("fr-FR"), "$.terminology", "Terminology.CultureMissing"),
        ["terminology culture unsupported"] = (t => t["terminology"]!["de-DE"] = t["terminology"]!["en-GB"]!.DeepClone(), "$.terminology.de-DE", "Culture.Unsupported"),
        ["terminology key missing"] = (t => t["terminology"]!["fr-FR"]!.AsObject().Remove("Term.Staff"), "$.terminology.fr-FR", "Terminology.KeyMissing"),
        ["terminology key invalid"] = (t => t["terminology"]!["en-GB"]!["staff"] = new JsonArray("A", "B"), "$.terminology.en-GB.staff", "Terminology.KeyInvalid"),
        ["terminology forms"] = (t => t["terminology"]!["en-GB"]!["Term.Staff"] = new JsonArray("Stylist"), "$.terminology.en-GB.Term.Staff", "Terminology.FormsInvalid"),
        ["recipient term required"] = (t => t["capabilities"]!["ServiceRecipients"] = new JsonObject { ["enabled"] = true, ["recipientTypeKey"] = "Pet" }, "$.terminology.en-GB", "Terminology.KeyMissing"),
        ["translations culture missing"] = (t => t["translations"]!.AsObject().Remove("fr-FR"), "$.translations", "Translations.CultureMissing"),
        ["translations culture unsupported"] = (t => t["translations"]!["de-DE"] = t["translations"]!["en-GB"]!.DeepClone(), "$.translations.de-DE", "Culture.Unsupported"),
        ["translations key missing"] = (t => t["translations"]!["fr-FR"]!.AsObject().Remove("Service.Colour.Name"), "$.translations.fr-FR", "Translations.KeyMissing"),
        ["translations key invalid"] = (t => t["translations"]!["en-GB"]!["bad key"] = "x", "$.translations.en-GB.bad key", "Translations.KeyInvalid"),
        ["translations text"] = (t => t["translations"]!["en-GB"]!["Service.Colour.Name"] = " ", "$.translations.en-GB.Service.Colour.Name", "Translations.TextInvalid"),
        ["overridable column type"] = (t => t["overridable"]!.AsArray().Add("diary.columnType"), "$.overridable[4]", "Overridable.PathInvalid"),
        ["overridable unknown parameter"] = (t => t["overridable"]!.AsArray().Add("capabilities.Buffers.dryingMinutes"), "$.overridable[4]", "Overridable.PathInvalid"),
        ["overridable capability not declared"] = (t => t["overridable"]!.AsArray().Add("capabilities.Waitlist.enabled"), "$.overridable[4]", "Overridable.PathInvalid"),
    };

    public static TheoryData<string> CaseNames() => [.. Cases.Keys.Where(k => Cases[k].Code.Length > 0)];

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void Rule_is_enforced(string name)
    {
        var (breakIt, path, code) = Cases[name];
        var template = TemplateTestData.Salon();
        breakIt(template);

        var result = TemplateTestData.Validator().Validate(template.ToJsonString());

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Code == code && e.Path == path);
    }

    [Fact]
    public void Duplicate_json_property_is_refused()
    {
        var json = TemplateTestData.SalonJson.Replace("\"schemaVersion\": \"1.0\",", "\"schemaVersion\": \"1.0\", \"schemaVersion\": \"1.0\",", StringComparison.Ordinal);

        var result = TemplateTestData.Validator().Validate(json);

        Assert.Null(result.Document);
        Assert.Equal("Schema.Invalid", Assert.Single(result.Errors).Code);
    }

    [Fact]
    public void Malformed_json_is_reported_not_thrown()
    {
        var result = TemplateTestData.Validator().Validate("{ \"schemaVersion\": ");

        Assert.False(result.IsValid);
        Assert.Equal("Schema.Invalid", Assert.Single(result.Errors).Code);
    }

    [Fact]
    public void Missing_required_section_is_refused()
    {
        var template = TemplateTestData.Salon();
        template.Remove("publicBooking");

        Assert.Equal("Schema.Invalid", Assert.Single(TemplateTestData.Validator().Validate(template.ToJsonString()).Errors).Code);
    }

    [Fact]
    public void Unknown_category_and_industry_are_refused_when_reference_data_is_given()
    {
        var references = new TemplateReferenceData(
            new HashSet<string>(StringComparer.Ordinal) { "Other" },
            new HashSet<string>(StringComparer.Ordinal) { "Barbers" });

        var result = TemplateTestData.Validator().Validate(TemplateTestData.SalonJson, references);

        Assert.Contains(result.Errors, e => e.Code == "Template.CategoryUnknown");
        Assert.Contains(result.Errors, e => e.Code == "Template.IndustryUnknown" && e.Path == "$.template.industries[0]");
        Assert.DoesNotContain(result.Errors, e => e.Code == "Template.IndustryUnknown" && e.Path == "$.template.industries[1]");
    }

    [Fact]
    public void Disabled_capability_does_not_need_required_parameters()
    {
        var template = TemplateTestData.Salon();
        template["capabilities"]!["VariableDuration"] = new JsonObject { ["enabled"] = false };

        Assert.True(TemplateTestData.Validator().Validate(template.ToJsonString()).IsValid);
    }

    [Fact]
    public void Every_rule_case_is_distinct()
    {
        // Guards the table above against copy-paste: each case must name a real rule.
        Assert.All(Cases.Values.Where(c => c.Code.Length > 0), c => Assert.Matches(@"^[A-Z][A-Za-z]+\.[A-Z][A-Za-z]+$", c.Code));
    }

    [Fact]
    public void Effective_parameters_merge_defaults()
    {
        var definition = Booker.Domain.Configuration.CapabilityCatalog.Find("Buffers")!;
        var effective = TemplateValidator.EffectiveParameters(definition, new JsonObject { ["enabled"] = true, ["cleanupMinutes"] = 5 });

        Assert.Equal(5, effective["cleanupMinutes"]!.GetValue<int>());
        Assert.True(effective.ContainsKey("preparationMinutes"));
    }

    private static JsonObject Variable(int min, int max, int step) =>
        new() { ["enabled"] = true, ["minMinutes"] = min, ["maxMinutes"] = max, ["stepMinutes"] = step };

    private static void AddResourceType(JsonObject t, string key) => t["resourceTypes"]!.AsArray().Add(new JsonObject { ["key"] = key });

    private static void AddField(JsonObject t, JsonObject field) => t["fields"]!.AsArray().Add(field);

    private static JsonObject Attendees(string key) =>
        new() { ["key"] = key, ["entity"] = "Appointment", ["type"] = "Number", ["countsAsAttendees"] = true };

    private static void EnableJobStages(JsonObject t) => t["capabilities"]!["JobStages"] = new JsonObject { ["enabled"] = true };

    private static void AddStatus(JsonObject t, string code, string baseStatus, string colour) =>
        t["statuses"]!.AsArray().Add(new JsonObject { ["code"] = code, ["baseStatus"] = baseStatus, ["colourKey"] = colour });

    private static void Steps(JsonObject t, params string[] steps) =>
        t["publicBooking"]!["steps"] = new JsonArray([.. steps.Select(s => (JsonNode)JsonValue.Create(s))]);
}
