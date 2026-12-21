using Booker.Application.Booking;
using Booker.Application.Configuration;
using Booker.Application.Management;
using Booker.Application.Templates;
using Booker.Domain.Booking;
using Booker.Domain.Configuration;
using Booker.Domain.Management;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>
/// Phase 7 acceptance: every industry in the catalogue runs on the same engine. For one industry of each of the
/// templates (the 12 of the catalogue and, since Phase 14, the rehearsal rooms template) the test applies the industry, sets the business up from the template's defaults the way onboarding
/// does (resources per resource type, the default services with their requirements, a service area where the
/// template uses them) and books every default service through <see cref="AppointmentBookingService"/>. Nothing
/// in the test, or in the engine, depends on which industry it is.
/// </summary>
public sealed class IndustryCatalogueTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IServiceProvider Services => sql.Web.Services;

    public static readonly TheoryData<string, string> Industries = new()
    {
        { "Hairdressers", "salon.treatment" },
        { "Physiotherapists", "health.clinical" },
        { "Counsellors", "therapy.counselling" },
        { "PersonalTrainers", "coaching.personal" },
        { "YogaStudios", "classes.group" },
        { "DrivingInstructors", "education.lessons" },
        { "Accountants", "professional.consultation" },
        { "Plumbers", "mobile.onsite" },
        { "CarGarages", "workshop.repairs" },
        { "EstateAgents", "property.viewings" },
        { "Photographers", "studio.creative" },
        { "BridalBoutiques", "fittings.personal" },
        { "MusicRehearsalRooms", "studio.music-rehearsal" },
    };

    [Fact]
    public async Task Every_industry_is_available_on_the_published_version_of_its_categorys_template()
    {
        using var scope = Services.CreateScope();
        var industries = await scope.ServiceProvider.GetRequiredService<IReferenceDataRepository>().ListIndustriesAsync(Ct);
        var templates = scope.ServiceProvider.GetRequiredService<ITemplateRepository>();

        var real = industries.Where(i => i.IndustryId < 9000).ToList();
        Assert.True(real.Count >= 56, $"Only {real.Count} industries.");
        Assert.All(real, i => Assert.True(i.IsAvailable, i.Code));
        Assert.Equal(12, real.Select(i => i.CategoryCode).Distinct().Count());
        foreach (var group in real.GroupBy(i => i.TemplateCode!))
        {
            var published = await templates.FindAsync(group.Key, cancellationToken: Ct);
            Assert.Equal(TemplateVersionStatus.Published, published!.Status);
            Assert.All(group, i => Assert.Equal(published.TemplateVersionId, i.CurrentTemplateVersionId));
            Assert.Single(group.Select(i => i.CategoryCode).Distinct());
        }
    }

    [Theory]
    [MemberData(nameof(Industries))]
    public async Task Each_industry_books_all_its_default_services_through_the_one_engine(string industryCode, string templateCode)
    {
        var world = await BookingWorld.CreateAsync(Services, "Catalogue " + industryCode, Ct);
        var tenant = world.Owner.TenantId;
        ResolvedConfiguration resolved;
        BookingConfiguration configuration;
        using (var setup = Services.CreateScope())
        {
            var industry = (await setup.ServiceProvider.GetRequiredService<IReferenceDataRepository>().ListIndustriesAsync(Ct)).Single(i => i.Code == industryCode);
            await setup.ServiceProvider.GetRequiredService<TenantConfigurationService>().ApplyIndustryAsync(tenant, world.Owner.UserId, industry.IndustryId, Ct);
            resolved = (await setup.ServiceProvider.GetRequiredService<ConfigurationResolver>().ResolveAsync(tenant, Ct))!;
            configuration = await setup.ServiceProvider.GetRequiredService<IBookingConfigurationProvider>().GetAsync(tenant, Ct);
        }

        Assert.Equal(templateCode, resolved.Template.TemplateCode);
        Assert.NotEmpty(resolved.Template.Services);
        // Nothing is filtered away: the business runs with every capability its template enables.
        Assert.Equal(resolved.Template.Capabilities.Where(c => c.IsEnabled).Select(c => c.Code).Order(), resolved.Capabilities.Keys.Order());

        // Set up as onboarding does, from the template alone.
        var staffId = await world.StaffAsync("Sam", Ct, fromHour: 6, toHour: 22);
        var typeIds = new Dictionary<string, int>(StringComparer.Ordinal);
        long customerId;
        long? recipientId = null;
        using (var setup = Services.CreateScope())
        {
            var resources = setup.ServiceProvider.GetRequiredService<IResourceRepository>();
            foreach (var type in await resources.ListTypesAsync(tenant, Ct))
            {
                typeIds[type.TypeKey] = type.ResourceTypeId;
                await resources.CreateAsync(world.Actor, new ResourceInput(type.ResourceTypeId, world.LocationId, type.TypeKey + " 1", type.DefaultCapacity, "teal", true, 0), Ct);
            }

            Assert.Equal(resolved.Template.ResourceTypes.Select(t => t.Key).Order(), typeIds.Keys.Order());

            var customers = setup.ServiceProvider.GetRequiredService<ICustomerRepository>();
            customerId = await customers.CreateAsync(world.Actor, new CustomerInput("Casey", null, null, null, null, null, true, true,
                new PostalAddress("1 High Street", null, "London", null, "SW1A 1AA", "GB")), Ct);
            if (resolved.Capability("ServiceRecipients") is { } recipients)
            {
                recipientId = await customers.CreateRecipientAsync(world.Actor, customerId, recipients.Parameter<string>("recipientTypeKey")!, "First", Ct);
            }

            if (configuration.ServiceAreas)
            {
                await setup.ServiceProvider.GetRequiredService<IServiceAreaRepository>()
                    .SaveAsync(world.Actor, null, null, new ServiceAreaInput("Central", 15, true, ["SW1"], [staffId]), Ct);
            }
        }

        var serviceIds = new List<(TemplateService Template, int ServiceId)>();
        using (var setup = Services.CreateScope())
        {
            var repository = setup.ServiceProvider.GetRequiredService<IServiceRepository>();
            var order = 0;
            foreach (var template in resolved.Template.Services)
            {
                var requirements = template.Requirements
                    .Select(r => new ServiceRequirement(r.Kind, r.Kind == RequirementKind.Resource ? typeIds[r.ResourceTypeKey!] : null, r.Quantity))
                    .ToList();
                var id = await repository.CreateAsync(world.Actor, new ServiceInput(null, template.Key, null, template.DurationMinutes, template.PricingMode,
                    template.PricingMode == PricingMode.Free ? null : 50m, configuration.UsesBuffers ? template.PreparationMinutes : 0,
                    configuration.UsesBuffers ? template.CleanupMinutes : 0, Math.Max(1, template.Capacity), "blue", true, order++, requirements, template.Key), Ct);
                if (requirements.Any(r => r.Kind == RequirementKind.Staff))
                {
                    await repository.ReplaceStaffAsync(world.Actor, id, [staffId], Ct);
                }

                serviceIds.Add((template, id));
            }
        }

        // One booking per default service, a day apart, through the one engine with the business's own configuration.
        using var scope = Services.CreateScope();
        var engine = BookingWorld.Engine(scope);
        var appointments = scope.ServiceProvider.GetRequiredService<IAppointmentRepository>();
        var fieldValues = await RequiredFields.ForAsync(Services, tenant, Ct);
        for (var i = 0; i < serviceIds.Count; i++)
        {
            var (template, serviceId) = serviceIds[i];
            var result = await engine.CreateAsync(world.Request(BookingWorld.At(9, dayOffset: i), serviceId, customerId, r => r with
            {
                Attendees = [new BookingAttendee(customerId, recipientId)],
                FieldValues = fieldValues,
            }), Ct);

            Assert.Equal(resolved.BookingRules.DefaultInitialStatus.ToString(), result.Plan.StatusCode);
            Assert.Equal(template.DurationMinutes, (int)(result.Plan.EndUtc - result.Plan.StartUtc).TotalMinutes);
            var needsStaff = template.Requirements.Any(r => r.Kind == RequirementKind.Staff) && configuration.StaffMode != AllocationMode.None;
            var resourceNeeds = configuration.ResourceMode == AllocationMode.None ? 0 : template.Requirements.Count(r => r.Kind == RequirementKind.Resource);
            Assert.Equal(needsStaff ? [staffId] : [], result.Plan.Staff.Select(s => s.OwnerId));
            Assert.Equal(resourceNeeds, result.Plan.Resources.Count);
            Assert.Equal(template.Capacity > 1 && configuration.GroupSessions ? template.Capacity : 1, result.Plan.Capacity);

            var stored = (await appointments.GetAsync(tenant, result.AppointmentId, Ct))!;
            var attendee = Assert.Single(stored.Attendees);
            Assert.Equal(recipientId, attendee.ServiceRecipientId);
            Assert.Equal(template.Key, Assert.Single(stored.Services).Name);
        }
    }
}
