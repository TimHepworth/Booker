using System.Text.Json.Nodes;
using Booker.Application.Configuration;
using Booker.Application.Templates;
using Booker.Application.Tenancy;
using Booker.Domain.Configuration;
using Microsoft.Extensions.Options;

namespace Booker.UnitTests.Templates;

public sealed class ConfigurationResolutionTests
{
    [Fact]
    public void Capabilities_get_catalogue_defaults_and_disabled_ones_are_left_out()
    {
        var template = Snapshot(
            new TemplateCapability("Buffers", true, new JsonObject { ["cleanupMinutes"] = 5 }),
            new TemplateCapability("Deposits", false, []),
            new TemplateCapability("NotInCatalogue", true, []));

        var resolved = ConfigurationResolver.ResolveCapabilities(template, new Dictionary<string, string>());

        Assert.Equal(["Buffers"], resolved.Keys);
        Assert.Equal(5, resolved["Buffers"].Parameter<int>("cleanupMinutes"));
        Assert.Equal(0, resolved["Buffers"].Parameter<int>("preparationMinutes"));
    }

    [Fact]
    public void A_capability_switched_off_by_its_parameter_is_not_enabled()
    {
        var template = Snapshot(new TemplateCapability("StaffAllocation", true, new JsonObject { ["mode"] = "None" }));

        Assert.Empty(ConfigurationResolver.ResolveCapabilities(template, new Dictionary<string, string>()));
    }

    [Fact]
    public void Capability_overrides_change_parameters_and_can_switch_a_capability_off()
    {
        var template = Snapshot(
            new TemplateCapability("Buffers", true, new JsonObject { ["cleanupMinutes"] = 5 }),
            new TemplateCapability("CustomerHistory", true, []));
        var overrides = new Dictionary<string, string>
        {
            ["capabilities.Buffers.cleanupMinutes"] = "20",
            ["capabilities.CustomerHistory.enabled"] = "false",
        };

        var resolved = ConfigurationResolver.ResolveCapabilities(template, overrides);

        Assert.Equal(20, resolved["Buffers"].Parameter<int>("cleanupMinutes"));
        Assert.False(resolved.ContainsKey("CustomerHistory"));
        Assert.Equal(5, template.Capabilities[0].Parameters["cleanupMinutes"]!.GetValue<int>()); // the snapshot is not changed
    }

    [Fact]
    public void Diary_and_booking_rule_overrides_apply_to_the_named_setting_only()
    {
        var template = Snapshot();
        var overrides = new Dictionary<string, string>
        {
            ["diary.slotIntervalMinutes"] = "30",
            ["diary.defaultView"] = "\"Week\"",
            ["bookingRules.minNoticeMinutes"] = "0",
        };

        var diary = OverrideApplier.ApplySection(template.Diary, "diary", overrides);
        var rules = OverrideApplier.ApplySection(template.BookingRules, "bookingRules", overrides);

        Assert.Equal(template.Diary with { SlotIntervalMinutes = 30, DefaultView = DiaryView.Week }, diary);
        Assert.Equal(template.BookingRules with { MinNoticeMinutes = 0 }, rules);
    }

    [Fact]
    public void Overridable_paths_come_from_the_template()
    {
        var template = Snapshot() with { Overridable = ["diary.slotIntervalMinutes", "terminology.*"] };

        Assert.True(template.AllowsOverride("diary.slotIntervalMinutes"));
        Assert.True(template.AllowsOverride("terminology.Term.Customer"));
        Assert.False(template.AllowsOverride("diary.defaultView"));
        Assert.False((template with { Overridable = [] }).AllowsOverride("terminology.Term.Customer"));
    }

    [Fact]
    public void Overrides_apply_to_the_template_json_for_validation()
    {
        var source = TemplateTestData.Salon();

        OverrideApplier.ApplyToSource(source, new Dictionary<string, string>
        {
            ["diary.slotIntervalMinutes"] = "7",
            ["capabilities.Buffers.cleanupMinutes"] = "10",
            ["terminology.Term.Customer"] = "\"ignored\"",
        });

        Assert.Equal(7, source["diary"]!["slotIntervalMinutes"]!.GetValue<int>());
        Assert.Equal(10, source["capabilities"]!["Buffers"]!["cleanupMinutes"]!.GetValue<int>());
        Assert.Contains(TemplateTestData.Validator().Validate(source.ToJsonString()).Errors, e => e.Code == "Diary.SlotInvalid");
    }

    [Fact]
    public void Terms_resolve_business_then_industry_then_template_then_platform()
    {
        var tenant = new TerminologySet();
        tenant.Add("en-GB", "Term.Customer", new TermForms("Guest", "Guests"));
        var industry = new TerminologySet();
        industry.Add("en-GB", "Term.Staff", new TermForms("Groomer", "Groomers"));
        var template = new TerminologySet();
        template.Add("en-GB", "Term.Customer", new TermForms("Client", "Clients"));
        template.Add("en-GB", "Term.Staff", new TermForms("Stylist", "Stylists"));
        template.Add("en-GB", "Term.Service", new TermForms("Treatment", "Treatments"));
        template.Add("en-GB", "Term.ResourceType.Chair", new TermForms("Chair", "Chairs"));
        var configuration = Resolved(Snapshot() with { Terminology = template }, tenant, industry);
        var service = Terminology();

        Assert.Equal(TerminologySource.Tenant, service.Resolve(configuration, "Term.Customer", "en-GB").Source);
        Assert.Equal("Groomers", service.Resolve(configuration, "Term.Staff", "en-GB").Forms.Plural);
        Assert.Equal(TerminologySource.Template, service.Resolve(configuration, "Term.Service", "en-GB").Source);
        Assert.Equal(TerminologySource.Platform, service.Resolve(configuration, "Term.Location", "en-GB").Source);
        // French: no layer has French terms here, so the platform's French wins over English business terms...
        Assert.Equal(("Client", "fr-FR"), Pick(service.Resolve(configuration, "Term.Customer", "fr-FR")));
        // ...and a term only defined in English falls back to the default culture.
        Assert.Equal(("Chair", "en-GB"), Pick(service.Resolve(configuration, "Term.ResourceType.Chair", "fr-FR")));
        Assert.Equal("Term.Nothing", service.Resolve(configuration, "Term.Nothing", "fr-FR").Forms.Singular);
    }

    private static (string, string) Pick(ResolvedTerm term) => (term.Forms.Singular, term.Culture);

    private static TerminologyService Terminology()
    {
        var options = new TenancyOptions();
        options.SupportedCultures.Add("en-GB");
        options.SupportedCultures.Add("fr-FR");
        return new TerminologyService(new FakePlatformTerminology(), Options.Create(options));
    }

    private static ResolvedConfiguration Resolved(TemplateSnapshot template, TerminologySet tenant, TerminologySet industry) =>
        new(1, 101, "Industry", template, template.Diary, template.BookingRules,
            new Dictionary<string, ResolvedCapability>(), new Dictionary<string, string>(), tenant, industry);

    private static TemplateSnapshot Snapshot(params TemplateCapability[] capabilities) => new(
        1, "test.template", 1, "1.0", TemplateVersionStatus.Published, "Category",
        new DiarySettings(DiaryView.Day, DiaryView.Agenda, DiaryColumnType.Staff, 30, 15, "08:00", "20:00"),
        new BookingRules(60, 90, 1440, InitialAppointmentStatus.Confirmed, InitialAppointmentStatus.Confirmed, false),
        capabilities, [], [], [], [], [PublicBookingStep.Service, PublicBookingStep.DateTime, PublicBookingStep.Details, PublicBookingStep.Review],
        new DisplaySection(), [], TerminologySet.Empty, new Dictionary<string, IReadOnlyDictionary<string, string>>());

    private sealed class FakePlatformTerminology : IPlatformTerminology
    {
        public TermForms? Find(string termKey, string culture) => (termKey, culture) switch
        {
            ("Term.Customer", "fr-FR") => new TermForms("Client", "Clients"),
            ("Term.Location", _) => new TermForms("Location", "Locations"),
            _ => null,
        };
    }
}
