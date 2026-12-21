using Booker.Application.Booking;
using Booker.Application.Configuration;
using Booker.Application.Management;
using Booker.Application.Templates;
using Booker.Domain.Booking;
using Booker.Domain.Configuration;
using Booker.Domain.Management;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>A business set up from its industry's template, as onboarding does, with every default service bookable online.</summary>
internal sealed record PublicBusinessSetup(int TenantId, long OwnerUserId, string Slug, IReadOnlyDictionary<string, int> ServiceIds, TestOwner? Owner = null)
{
    public static async Task<PublicBusinessSetup> CreateAsync(IServiceProvider services, string industryCode, CancellationToken ct, string? extraStaff = null)
    {
        var world = await BookingWorld.CreateAsync(services, "Public " + industryCode, ct);
        var tenant = world.Owner.TenantId;
        ResolvedConfiguration resolved;
        BookingConfiguration configuration;
        using (var setup = services.CreateScope())
        {
            var industry = (await setup.ServiceProvider.GetRequiredService<IReferenceDataRepository>().ListIndustriesAsync(ct)).Single(i => i.Code == industryCode);
            await setup.ServiceProvider.GetRequiredService<TenantConfigurationService>().ApplyIndustryAsync(tenant, world.Owner.UserId, industry.IndustryId, ct);
            resolved = (await setup.ServiceProvider.GetRequiredService<ConfigurationResolver>().ResolveAsync(tenant, ct))!;
            configuration = await setup.ServiceProvider.GetRequiredService<IBookingConfigurationProvider>().GetAsync(tenant, ct);
        }

        var staffIds = new List<int> { await world.StaffAsync("Sam", ct, fromHour: 6, toHour: 22) };
        if (extraStaff is not null)
        {
            staffIds.Add(await world.StaffAsync(extraStaff, ct, fromHour: 6, toHour: 22));
        }

        var typeIds = new Dictionary<string, int>(StringComparer.Ordinal);
        using (var setup = services.CreateScope())
        {
            var resources = setup.ServiceProvider.GetRequiredService<IResourceRepository>();
            foreach (var type in await resources.ListTypesAsync(tenant, ct))
            {
                typeIds[type.TypeKey] = type.ResourceTypeId;
                await resources.CreateAsync(world.Actor, new ResourceInput(type.ResourceTypeId, world.LocationId, type.TypeKey + " 1", type.DefaultCapacity, "teal", true, 0), ct);
            }

            if (configuration.ServiceAreas)
            {
                await setup.ServiceProvider.GetRequiredService<IServiceAreaRepository>()
                    .SaveAsync(world.Actor, null, null, new ServiceAreaInput("Central", 15, true, ["SW1"], staffIds), ct);
            }
        }

        var serviceIds = new Dictionary<string, int>(StringComparer.Ordinal);
        using (var setup = services.CreateScope())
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
                    configuration.UsesBuffers ? template.CleanupMinutes : 0, Math.Max(1, template.Capacity), "blue", true, order++, requirements, template.Key), ct);
                if (requirements.Any(r => r.Kind == RequirementKind.Staff))
                {
                    await repository.ReplaceStaffAsync(world.Actor, id, staffIds, ct);
                }

                serviceIds[template.Key] = id;
            }
        }

        return new PublicBusinessSetup(tenant, world.Owner.UserId, world.Owner.Slug, serviceIds, world.Owner);
    }
}
