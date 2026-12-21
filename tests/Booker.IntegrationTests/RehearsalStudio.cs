using Booker.Application.Booking;
using Booker.Application.Configuration;
using Booker.Application.Management;
using Booker.Application.PublicBooking;
using Booker.Application.Templates;
using Booker.Domain.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>
/// A rehearsal studio set up from the industry's template, as onboarding and the owner would: three rooms of
/// different sizes with their own hourly rates, one engineer, and the template's two booking types.
/// </summary>
internal sealed record RehearsalStudio(
    BookingWorld World, ResolvedConfiguration Resolved, BookingConfiguration Configuration,
    int SmallRoom, int MediumRoom, int LargeRoom, int Engineer, int RoomHire, int RoomWithEngineer, IReadOnlyDictionary<string, int> Fields)
{
    public int TenantId => World.Owner.TenantId;

    public string Slug => World.Owner.Slug;

    public int Field(string key) => Fields[key];

    public static async Task<RehearsalStudio> CreateAsync(IServiceProvider services, CancellationToken ct)
    {
        var world = await BookingWorld.CreateAsync(services, "Rehearsal rooms", ct);
        var tenant = world.Owner.TenantId;
        ResolvedConfiguration resolved;
        BookingConfiguration configuration;
        using (var setup = services.CreateScope())
        {
            var industry = (await setup.ServiceProvider.GetRequiredService<IReferenceDataRepository>().ListIndustriesAsync(ct)).Single(i => i.Code == "MusicRehearsalRooms");
            await setup.ServiceProvider.GetRequiredService<TenantConfigurationService>().ApplyIndustryAsync(tenant, world.Owner.UserId, industry.IndustryId, ct);
            resolved = (await setup.ServiceProvider.GetRequiredService<ConfigurationResolver>().ResolveAsync(tenant, ct))!;
            configuration = await setup.ServiceProvider.GetRequiredService<IBookingConfigurationProvider>().GetAsync(tenant, ct);
        }

        var engineer = await world.StaffAsync("Eddie", ct, fromHour: 8, toHour: 20);
        int small, medium, large, roomTypeId;
        using (var setup = services.CreateScope())
        {
            var resources = setup.ServiceProvider.GetRequiredService<IResourceRepository>();
            roomTypeId = Assert.Single(await resources.ListTypesAsync(tenant, ct)).ResourceTypeId;
            small = await resources.CreateAsync(world.Actor, new ResourceInput(roomTypeId, world.LocationId, "Small", 4, "teal", true, 10), ct);
            medium = await resources.CreateAsync(world.Actor, new ResourceInput(roomTypeId, world.LocationId, "Medium", 6, "blue", true, 20), ct);
            large = await resources.CreateAsync(world.Actor, new ResourceInput(roomTypeId, world.LocationId, "Large", 10, "purple", true, 30), ct);
        }

        var serviceIds = new Dictionary<string, int>(StringComparer.Ordinal);
        using (var setup = services.CreateScope())
        {
            var repository = setup.ServiceProvider.GetRequiredService<IServiceRepository>();
            var order = 0;
            foreach (var template in resolved.Template.Services)
            {
                var requirements = template.Requirements
                    .Select(r => new ServiceRequirement(r.Kind, r.Kind == RequirementKind.Resource ? roomTypeId : null, r.Quantity))
                    .ToList();
                var id = await repository.CreateAsync(world.Actor, new ServiceInput(null, template.Key, null, template.DurationMinutes, template.PricingMode,
                    20m, template.PreparationMinutes, template.CleanupMinutes, 1, "blue", true, order++, requirements, template.Key), ct);

                // Each room has its own hourly rate (KB_ServiceResources.PriceOverride).
                await repository.ReplaceResourcesAsync(world.Actor, id,
                    [new ServiceResourceOption(small, 15m), new ServiceResourceOption(medium, 25m), new ServiceResourceOption(large, 40m)], ct);
                if (requirements.Any(r => r.Kind == RequirementKind.Staff))
                {
                    await repository.ReplaceStaffAsync(world.Actor, id, [engineer], ct);
                }

                serviceIds[template.Key] = id;
            }
        }

        IReadOnlyList<CustomFieldDefinition> fields;
        using (var setup = services.CreateScope())
        {
            fields = await setup.ServiceProvider.GetRequiredService<ICustomFieldRepository>().ListAsync(tenant, FieldEntity.Appointment, ct);
        }

        return new RehearsalStudio(world, resolved, configuration, small, medium, large, engineer, serviceIds["RoomHire"], serviceIds["RoomWithEngineer"],
            fields.ToDictionary(f => f.FieldKey, f => f.CustomFieldDefinitionId, StringComparer.Ordinal));
    }

    /// <summary>A staff booking of a room (or any room when none is named) for a band.</summary>
    public BookingRequest Hire(DateTime startUtc, int? room, long customerId, int minutes = 120, decimal? musicians = 4, int? service = null) =>
        World.Request(startUtc, service ?? RoomHire, customerId, r => r with
        {
            Services = [new BookingServiceLine(service ?? RoomHire, minutes)],
            ResourceIds = room is { } id ? [id] : [],
            FieldValues = musicians is { } count ? [new CustomFieldValue(Field("Musicians"), "Musicians", Number: count)] : [],
        });

    public PublicDetails Details(PublicCatalogue catalogue, string name, int musicians, string? band = null) =>
        new(name, name + "@example.test", null, catalogue.Business.DefaultCulture, null,
            [new CustomFieldValue(Field("Musicians"), "Musicians", Number: musicians), .. band is null ? Array.Empty<CustomFieldValue>() : [new CustomFieldValue(Field("BandName"), "BandName", Text: band)]]);
}
