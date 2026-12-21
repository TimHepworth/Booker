using Booker.Application.Booking;
using Booker.Application.Management;
using Booker.Domain.Booking;
using Booker.Domain.Configuration;
using Booker.Domain.Management;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>Gives the engine a fixed configuration, so a test can be any kind of business without a template.</summary>
internal sealed class FixedConfigurationProvider(BookingConfiguration configuration) : IBookingConfigurationProvider
{
    public Task<BookingConfiguration> GetAsync(int tenantId, CancellationToken cancellationToken = default) => Task.FromResult(configuration);
}

/// <summary>A clock set to a chosen time, for reservation expiry tests.</summary>
internal sealed class ShiftedClock(TimeSpan shift) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + shift;
}

/// <summary>
/// A business set up for booking tests through the Phase 3 repositories: one location open every day, staff working
/// every day, services, resources and customers. Times are on <see cref="Day"/>, a Monday in London summer time.
/// </summary>
internal sealed class BookingWorld
{
    public static readonly DateOnly Day = new(2030, 6, 3);

    private readonly IServiceProvider services;

    private BookingWorld(IServiceProvider services, TestOwner owner)
    {
        this.services = services;
        Owner = owner;
    }

    public TestOwner Owner { get; }

    public Actor Actor => new(Owner.TenantId, Owner.UserId);

    public int LocationId { get; private set; }

    public static DateTime At(int hour, int minute = 0, int dayOffset = 0) =>
        BookingClock.ToUtc(Day.AddDays(dayOffset).ToDateTime(new TimeOnly(hour, minute)), "Europe/London");

    public static async Task<BookingWorld> CreateAsync(IServiceProvider services, string name, CancellationToken ct)
    {
        var owner = await TestData.CreateOwnerAsync(services, name);
        var world = new BookingWorld(services, owner);
        using var scope = services.CreateScope();
        var locations = scope.ServiceProvider.GetRequiredService<ILocationRepository>();
        world.LocationId = await locations.CreateAsync(world.Actor, new LocationInput("Main", "Europe/London", null, 0, null), ct);
        await locations.ReplaceOpeningHoursAsync(world.Actor, world.LocationId, EveryDay(8, 20), ct);
        return world;
    }

    public static IReadOnlyCollection<WeeklyInterval> EveryDay(int fromHour, int toHour, IntervalKind kind = IntervalKind.Working) =>
        [.. Enumerable.Range(1, 7).Select(d => new WeeklyInterval(d, new TimeOnly(fromHour, 0), new TimeOnly(toHour, 0), kind))];

    public async Task<int> StaffAsync(string name, CancellationToken ct, int fromHour = 9, int toHour = 17, params WeeklyInterval[] breaks)
    {
        using var scope = services.CreateScope();
        var staff = scope.ServiceProvider.GetRequiredService<IStaffRepository>();
        var id = await staff.CreateAsync(Actor, new StaffInput(name, null, null, "blue", true, 0, null), ct);
        await staff.ReplaceAvailabilityAsync(Actor, id, [.. EveryDay(fromHour, toHour), .. breaks], ct);
        return id;
    }

    public async Task<int> ServiceAsync(
        string name, int minutes, CancellationToken ct, decimal? price = 40m, PricingMode mode = PricingMode.Fixed, int preparation = 0, int cleanup = 0,
        int capacity = 1, IReadOnlyList<int>? staffIds = null, params ServiceRequirement[] requirements)
    {
        using var scope = services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IServiceRepository>();
        var id = await repository.CreateAsync(Actor, new ServiceInput(null, name, null, minutes, mode, mode == PricingMode.Free ? null : price, preparation, cleanup,
            capacity, "blue", true, 0, requirements.Length == 0 ? [new ServiceRequirement(RequirementKind.Staff, null, 1)] : requirements), ct);
        if (staffIds is { Count: > 0 })
        {
            await repository.ReplaceStaffAsync(Actor, id, staffIds, ct);
        }

        return id;
    }

    public async Task<int> ResourceTypeAsync(string key, bool pooled, CancellationToken ct)
    {
        using var scope = services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IResourceRepository>().CreateTypeAsync(Actor, key, key, pooled, 1, ct);
    }

    public async Task<int> ResourceAsync(int typeId, string name, int capacity, CancellationToken ct)
    {
        using var scope = services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IResourceRepository>()
            .CreateAsync(Actor, new ResourceInput(typeId, LocationId, name, capacity, "teal", true, 0), ct);
    }

    public async Task<long> CustomerAsync(string name, CancellationToken ct)
    {
        using var scope = services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ICustomerRepository>()
            .CreateAsync(Actor, new CustomerInput(name, null, null, null, null, null, true, true, null), ct);
    }

    public BookingRequest Request(DateTime startUtc, int serviceId, long customerId, Func<BookingRequest, BookingRequest>? change = null)
    {
        var request = new BookingRequest
        {
            TenantId = Owner.TenantId,
            ActorUserId = Owner.UserId,
            StartUtc = startUtc,
            Services = [new BookingServiceLine(serviceId)],
            Attendees = [new BookingAttendee(customerId)],
        };
        return change is null ? request : change(request);
    }

    /// <summary>The booking service in a new scope, with the business's real configuration or a fixed one.</summary>
    public static AppointmentBookingService Engine(IServiceScope scope, BookingConfiguration? configuration = null, TimeProvider? clock = null)
    {
        var args = new List<object>();
        if (configuration is not null)
        {
            args.Add(new FixedConfigurationProvider(configuration));
        }

        if (clock is not null)
        {
            args.Add(clock);
        }

        return ActivatorUtilities.CreateInstance<AppointmentBookingService>(scope.ServiceProvider, [.. args]);
    }

    public static AvailabilityService Availability(IServiceScope scope, BookingConfiguration? configuration = null) =>
        configuration is null
            ? scope.ServiceProvider.GetRequiredService<AvailabilityService>()
            : ActivatorUtilities.CreateInstance<AvailabilityService>(scope.ServiceProvider, new FixedConfigurationProvider(configuration));
}
