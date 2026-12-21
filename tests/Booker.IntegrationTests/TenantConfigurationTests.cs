using Booker.Application.Configuration;
using Booker.Application.Templates;
using Booker.Domain.Configuration;
using Booker.Domain.Exceptions;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>
/// Phase 2 acceptance: both templates load and resolve through the same generic code; overrides and terms are
/// per business; custom fields belong to one business.
/// </summary>
public sealed class TenantConfigurationTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IServiceProvider Services => sql.Web.Services;

    [Fact]
    public async Task A_business_without_an_industry_has_no_configuration_and_platform_terms()
    {
        var owner = await TestData.CreateOwnerAsync(Services, "New Business");
        using var scope = Services.CreateScope();

        var configuration = await scope.ServiceProvider.GetRequiredService<ConfigurationResolver>().ResolveAsync(owner.TenantId, Ct);
        var term = scope.ServiceProvider.GetRequiredService<TerminologyService>().Resolve(configuration, "Term.Customer", "fr-FR");

        Assert.Null(configuration);
        Assert.Equal(new TermForms("Client", "Clients"), term.Forms);
        Assert.Equal(TerminologySource.Platform, term.Source);
    }

    [Fact]
    public async Task Salon_template_resolves_with_its_capabilities_terms_and_fields()
    {
        var owner = await TestData.CreateOwnerAsync(Services, "Cut Above");
        using var scope = Services.CreateScope();
        await ApplyAsync(scope, owner, "Hairdressers");

        var configuration = (await scope.ServiceProvider.GetRequiredService<ConfigurationResolver>().ResolveAsync(owner.TenantId, Ct))!;
        var terms = scope.ServiceProvider.GetRequiredService<TerminologyService>();
        var fields = await scope.ServiceProvider.GetRequiredService<ICustomFieldRepository>().ListAsync(owner.TenantId, cancellationToken: Ct);

        Assert.Equal("salon.treatment", configuration.Template.TemplateCode);
        Assert.Equal("Hairdressers", configuration.IndustryCode);
        Assert.Equal(DiaryColumnType.Staff, configuration.Diary.ColumnType);
        Assert.True(configuration.IsEnabled("Buffers"));
        Assert.False(configuration.IsEnabled("ServiceRecipients"));
        Assert.Equal(5, configuration.Capability("Buffers")!.Parameter<int>("cleanupMinutes"));
        Assert.Equal(0, configuration.Capability("Buffers")!.Parameter<int>("preparationMinutes"));
        Assert.Equal("Stylists", terms.Resolve(configuration, "Term.Staff", "en-GB").Forms.Plural);
        Assert.Equal("Coiffeur", terms.Resolve(configuration, "Term.Staff", "fr-FR").Forms.Singular);
        Assert.Equal(TerminologySource.Template, terms.Resolve(configuration, "Term.Staff", "fr-FR").Source);

        var allergies = fields.Single(f => f.FieldKey == "Allergies");
        Assert.Equal(FieldEntity.Customer, allergies.Entity);
        Assert.Equal("Allergies et sensibilités", allergies.Labels["fr-FR"]);
        Assert.Equal(configuration.Template.TemplateVersionId, allergies.SourceTemplateVersionId);
    }

    [Fact]
    public async Task Education_template_resolves_through_the_same_code()
    {
        var owner = await TestData.CreateOwnerAsync(Services, "Keys and Chords");
        using var scope = Services.CreateScope();
        await ApplyAsync(scope, owner, "MusicTeachers");

        var configuration = (await scope.ServiceProvider.GetRequiredService<ConfigurationResolver>().ResolveAsync(owner.TenantId, Ct))!;
        var terms = scope.ServiceProvider.GetRequiredService<TerminologyService>();
        var fields = await scope.ServiceProvider.GetRequiredService<ICustomFieldRepository>().ListAsync(owner.TenantId, FieldEntity.ServiceRecipient, Ct);

        Assert.Equal("education.lessons", configuration.Template.TemplateCode);
        Assert.Equal(DiaryView.Week, configuration.Diary.DefaultView);
        Assert.Equal("Student", configuration.Capability("ServiceRecipients")!.Parameter<string>("recipientTypeKey"));
        Assert.Equal(40, configuration.Capability("Recurrence")!.Parameter<int>("maxOccurrences"));
        Assert.False(configuration.IsEnabled("Buffers"));
        Assert.Equal("Élèves", terms.Resolve(configuration, "Term.Recipient", "fr-FR").Forms.Plural);
        Assert.Equal("Instructor", terms.Resolve(configuration, "Term.Staff", "en-GB").Forms.Singular);

        var level = fields.Single(f => f.FieldKey == "Level");
        Assert.Equal(FieldDataType.Choice, level.DataType);
        Assert.Equal(["Beginner", "Intermediate", "Advanced"], level.Options.Select(o => o.OptionKey));
        Assert.All(level.Options, o => Assert.True(o.Labels.ContainsKey("fr-FR")));
    }

    [Fact]
    public async Task Changing_industry_adds_fields_and_keeps_existing_ones()
    {
        var owner = await TestData.CreateOwnerAsync(Services, "Changing Shop");
        using var scope = Services.CreateScope();
        await ApplyAsync(scope, owner, "Hairdressers");
        await ApplyAsync(scope, owner, "PrivateTutors");

        var fields = await scope.ServiceProvider.GetRequiredService<ICustomFieldRepository>().ListAsync(owner.TenantId, cancellationToken: Ct);
        var configuration = (await scope.ServiceProvider.GetRequiredService<ConfigurationResolver>().ResolveAsync(owner.TenantId, Ct))!;

        Assert.Contains(fields, f => f.FieldKey == "Allergies");
        Assert.Contains(fields, f => f.FieldKey == "LessonPlan");
        Assert.Equal("education.lessons", configuration.Template.TemplateCode);
    }

    [Fact]
    public async Task Overrides_the_template_allows_are_applied_and_others_refused()
    {
        var owner = await TestData.CreateOwnerAsync(Services, "Override Salon");
        using var scope = Services.CreateScope();
        await ApplyAsync(scope, owner, "Barbers");
        var service = scope.ServiceProvider.GetRequiredService<TenantConfigurationService>();
        var resolver = scope.ServiceProvider.GetRequiredService<ConfigurationResolver>();

        await service.SetOverrideAsync(owner.TenantId, owner.UserId, "diary.slotIntervalMinutes", "10", Ct);
        await service.SetOverrideAsync(owner.TenantId, owner.UserId, "capabilities.Buffers.cleanupMinutes", "15", Ct);
        var configuration = (await resolver.ResolveAsync(owner.TenantId, Ct))!;

        Assert.Equal(10, configuration.Diary.SlotIntervalMinutes);
        Assert.Equal(15, configuration.Capability("Buffers")!.Parameter<int>("cleanupMinutes"));
        Assert.Equal(15, configuration.Template.Diary.SlotIntervalMinutes); // the template itself is unchanged

        Assert.Equal("OverrideNotAllowed", (await Assert.ThrowsAsync<DomainValidationException>(() =>
            service.SetOverrideAsync(owner.TenantId, owner.UserId, "diary.columnType", "\"None\"", Ct))).ReasonCode);
        Assert.Equal("OverrideNotAllowed", (await Assert.ThrowsAsync<DomainValidationException>(() =>
            service.SetOverrideAsync(owner.TenantId, owner.UserId, "bookingRules.maxAdvanceDays", "10", Ct))).ReasonCode);
        Assert.Equal("OverrideInvalid", (await Assert.ThrowsAsync<DomainValidationException>(() =>
            service.SetOverrideAsync(owner.TenantId, owner.UserId, "diary.slotIntervalMinutes", "7", Ct))).ReasonCode);
        Assert.Equal("OverrideInvalid", (await Assert.ThrowsAsync<DomainValidationException>(() =>
            service.SetOverrideAsync(owner.TenantId, owner.UserId, "capabilities.Buffers.cleanupMinutes", "\"lots\"", Ct))).ReasonCode);

        await service.SetOverrideAsync(owner.TenantId, owner.UserId, "diary.slotIntervalMinutes", null, Ct);
        Assert.Equal(15, (await resolver.ResolveAsync(owner.TenantId, Ct))!.Diary.SlotIntervalMinutes);
    }

    [Fact]
    public async Task Terms_fall_back_from_business_to_industry_to_template_to_platform()
    {
        var owner = await TestData.CreateOwnerAsync(Services, "Words Salon");
        using var scope = Services.CreateScope();
        var industryId = await ApplyAsync(scope, owner, "NailSalons");
        var service = scope.ServiceProvider.GetRequiredService<TenantConfigurationService>();
        var resolver = scope.ServiceProvider.GetRequiredService<ConfigurationResolver>();
        var terms = scope.ServiceProvider.GetRequiredService<TerminologyService>();

        await service.SetTermAsync(owner.TenantId, owner.UserId, "Term.Customer", "en-GB", new TermForms("Guest", "Guests"), Ct);
        await using (var admin = await sql.OpenAdminAsync())
        {
            await using var command = new SqlCommand(
                "IF NOT EXISTS (SELECT 1 FROM dbo.KB_IndustryTerminology WHERE ScopeCode = 'Industry' AND ScopeId = @Id AND TermKey = 'Term.Staff' AND Culture = 'en-GB') " +
                "INSERT dbo.KB_IndustryTerminology (ScopeCode, ScopeId, TermKey, Culture, Singular, Plural) VALUES ('Industry', @Id, 'Term.Staff', 'en-GB', N'Nail technician', N'Nail technicians')", admin);
            command.Parameters.AddWithValue("@Id", (int)industryId);
            await command.ExecuteNonQueryAsync(Ct);
        }

        resolver.Evict(owner.TenantId);
        var configuration = (await resolver.ResolveAsync(owner.TenantId, Ct))!;

        Assert.Equal(("Guests", TerminologySource.Tenant), Pick(terms.Resolve(configuration, "Term.Customer", "en-GB")));
        Assert.Equal(("Clients", TerminologySource.Template), Pick(terms.Resolve(configuration, "Term.Customer", "fr-FR")));
        Assert.Equal(("Nail technicians", TerminologySource.Industry), Pick(terms.Resolve(configuration, "Term.Staff", "en-GB")));
        Assert.Equal(("Treatments", TerminologySource.Template), Pick(terms.Resolve(configuration, "Term.Service", "en-GB")));
        Assert.Equal(("Ressources", TerminologySource.Platform), Pick(terms.Resolve(configuration, "Term.Resource", "fr-FR")));
        Assert.Equal("Term.Unknown", terms.Resolve(configuration, "Term.Unknown", "fr-FR").Forms.Singular);

        await service.SetTermAsync(owner.TenantId, owner.UserId, "Term.Customer", "en-GB", null, Ct);
        Assert.Equal(TerminologySource.Template, terms.Resolve(await resolver.ResolveAsync(owner.TenantId, Ct), "Term.Customer", "en-GB").Source);
    }

    [Fact]
    public async Task Another_business_cannot_change_or_read_this_business_configuration()
    {
        var alice = await TestData.CreateOwnerAsync(Services, "Alice Nails");
        var bob = await TestData.CreateOwnerAsync(Services, "Bob Nails");
        using var scope = Services.CreateScope();
        await ApplyAsync(scope, alice, "NailSalons");
        await ApplyAsync(scope, bob, "NailSalons");
        var repository = scope.ServiceProvider.GetRequiredService<ITenantConfigurationRepository>();
        var service = scope.ServiceProvider.GetRequiredService<TenantConfigurationService>();
        await service.SetOverrideAsync(alice.TenantId, alice.UserId, "bookingRules.minNoticeMinutes", "240", Ct);
        await service.SetTermAsync(alice.TenantId, alice.UserId, "Term.Customer", "en-GB", new TermForms("Guest", "Guests"), Ct);

        // Alice acting on Bob's business: refused by the database.
        await Assert.ThrowsAsync<TenantAccessDeniedException>(() => repository.SetOverrideAsync(bob.TenantId, alice.UserId, "bookingRules.minNoticeMinutes", "1", Ct));
        await Assert.ThrowsAsync<TenantAccessDeniedException>(() => repository.SetTerminologyAsync(bob.TenantId, alice.UserId, "Term.Customer", "en-GB", new TermForms("X", "Y"), Ct));
        await Assert.ThrowsAsync<TenantAccessDeniedException>(() => repository.ApplyTemplateAsync(bob.TenantId, alice.UserId, 101, Ct));

        var bobs = await repository.GetAsync(bob.TenantId, Ct);
        Assert.Empty(bobs.Overrides);
        Assert.True(bobs.TenantTerminology.IsEmpty);
        Assert.Single((await repository.GetAsync(alice.TenantId, Ct)).Overrides);
    }

    [Fact]
    public async Task Custom_fields_and_values_belong_to_one_business()
    {
        var alice = await TestData.CreateOwnerAsync(Services, "Alice Fields");
        var bob = await TestData.CreateOwnerAsync(Services, "Bob Fields");
        using var scope = Services.CreateScope();
        var fields = scope.ServiceProvider.GetRequiredService<ICustomFieldRepository>();
        var labels = new Dictionary<string, string> { ["en-GB"] = "Size", ["fr-FR"] = "Taille" };

        var sizeId = await fields.CreateAsync(alice.TenantId, alice.UserId, new NewCustomField(
            FieldEntity.Customer, "Size", FieldDataType.Choice, false, null, null, null, true, false, 10, labels,
            [
                new NewCustomFieldOption("Small", 1, new Dictionary<string, string> { ["en-GB"] = "Small", ["fr-FR"] = "Petit" }),
                new NewCustomFieldOption("Large", 2, new Dictionary<string, string> { ["en-GB"] = "Large", ["fr-FR"] = "Grand" }),
            ]), Ct);
        var visitsId = await fields.CreateAsync(alice.TenantId, alice.UserId, new NewCustomField(
            FieldEntity.Customer, "Visits", FieldDataType.Number, false, null, 0, 100, false, false, 20,
            new Dictionary<string, string> { ["en-GB"] = "Visits", ["fr-FR"] = "Visites" }, []), Ct);

        await fields.SetValueAsync(alice.TenantId, 42, new CustomFieldValue(sizeId, OptionKey: "Large"), Ct);
        await fields.SetValueAsync(alice.TenantId, 42, new CustomFieldValue(visitsId, Number: 7), Ct);
        var values = await fields.ListValuesAsync(alice.TenantId, FieldEntity.Customer, 42, Ct);

        Assert.Equal("Large", values.Single(v => v.CustomFieldDefinitionId == sizeId).OptionKey);
        Assert.Equal(7m, values.Single(v => v.CustomFieldDefinitionId == visitsId).Number);
        Assert.Equal("FieldOptionUnknown", await ReasonAsync(() => fields.SetValueAsync(alice.TenantId, 42, new CustomFieldValue(sizeId, OptionKey: "Huge"), Ct)));
        Assert.Equal("FieldValueOutOfRange", await ReasonAsync(() => fields.SetValueAsync(alice.TenantId, 42, new CustomFieldValue(visitsId, Number: 500), Ct)));
        Assert.Equal("FieldValueTypeMismatch", await ReasonAsync(() => fields.SetValueAsync(alice.TenantId, 42, new CustomFieldValue(visitsId, Text: "seven"), Ct)));

        // Bob cannot use Alice's field definition, see her values or edit her fields.
        await Assert.ThrowsAsync<NotFoundException>(() => fields.SetValueAsync(bob.TenantId, 42, new CustomFieldValue(sizeId, OptionKey: "Small"), Ct));
        Assert.Empty(await fields.ListValuesAsync(bob.TenantId, FieldEntity.Customer, 42, Ct));
        Assert.DoesNotContain(await fields.ListAsync(bob.TenantId, cancellationToken: Ct), f => f.CustomFieldDefinitionId == sizeId);
        var size = (await fields.ListAsync(alice.TenantId, FieldEntity.Customer, Ct)).Single(f => f.CustomFieldDefinitionId == sizeId);
        var changes = new CustomFieldChanges(true, null, null, null, true, true, 5, true, new Dictionary<string, string>());
        await Assert.ThrowsAsync<TenantAccessDeniedException>(() => fields.UpdateAsync(bob.TenantId, alice.UserId, sizeId, size.RowVersion, changes, Ct));

        var newVersion = await fields.UpdateAsync(alice.TenantId, alice.UserId, sizeId, size.RowVersion, changes, Ct);
        Assert.NotEqual(size.RowVersion, newVersion);
        await Assert.ThrowsAsync<ConcurrencyConflictException>(() => fields.UpdateAsync(alice.TenantId, alice.UserId, sizeId, size.RowVersion, changes, Ct));
        Assert.Equal("Petit", (await fields.ListAsync(alice.TenantId, FieldEntity.Customer, Ct)).Single(f => f.CustomFieldDefinitionId == sizeId).Options[0].Labels["fr-FR"]);
    }

    private static async Task<short> ApplyAsync(IServiceScope scope, TestOwner owner, string industryCode)
    {
        var industries = await scope.ServiceProvider.GetRequiredService<IReferenceDataRepository>().ListIndustriesAsync(Ct);
        var industryId = industries.Single(i => i.Code == industryCode).IndustryId;
        await scope.ServiceProvider.GetRequiredService<TenantConfigurationService>().ApplyIndustryAsync(owner.TenantId, owner.UserId, industryId, Ct);
        return industryId;
    }

    private static (string, TerminologySource) Pick(ResolvedTerm term) => (term.Forms.Plural, term.Source);

    private static async Task<string> ReasonAsync(Func<Task> action) =>
        (await Assert.ThrowsAsync<DomainValidationException>(action)).ReasonCode;
}
