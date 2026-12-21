using Booker.Application.Booking;
using Booker.Application.Management;
using Booker.Domain.Booking;
using Booker.Domain.Configuration;
using Booker.Domain.Exceptions;
using static Booker.UnitTests.BookingEngineUnitTests;

namespace Booker.UnitTests;

/// <summary>
/// Engine freeze review (DEVELOPMENT_PLAN Phase 4, docs/ENGINE_FREEZE_REVIEW.md): each of the 12 business categories
/// of spec §12, and the rehearsal-rooms example of TEMPLATE_SCHEMA §6, expressed only as a configuration, services
/// and calendars, and booked through the same planner. If a category needed code of its own, it could not be
/// written here.
/// </summary>
public sealed class EngineFreezeReviewTests
{
    private static readonly DateTime Start = Utc("2027-06-08T09:00"); // Tuesday 10:00 in London

    public sealed record CategoryCase(
        string Category,
        BookingConfiguration Configuration,
        IReadOnlyList<PlanLine> Lines,
        IReadOnlyList<ResourceCalendar> Resources,
        int Capacity = 1,
        int? AttendeeCount = null,
        IReadOnlyList<int>? NamedResources = null);

    public sealed record Expected(int StaffPeople, int StaffAllocations, int ResourceAllocations, decimal? Price, int MinutesBlockedBeforeStart = 0);

    private const int Chair = 10, Room = 11, Studio = 12, Bay = 13, Kit = 14, Space = 15;

    private static ServiceRequirement Staff(int quantity = 1, int offset = 0, int? duration = null) => new(RequirementKind.Staff, null, quantity, offset, duration);

    private static ServiceRequirement Needs(int typeId, int quantity = 1) => new(RequirementKind.Resource, typeId, quantity);

    public static TheoryData<CategoryCase, Expected> Categories() => new()
    {
        // 1. Salon & treatment: staff columns, buffers, several services, a colour with processing time, deposit.
        {
            new CategoryCase("SalonTreatment",
                Config(buffers: true) with { MaxServicesPerBooking = 3, DepositMode = "Percent", DepositValue = 20 },
                [new PlanLine(Svc(1, "Cut", 45, price: 35m, cleanup: 5, staff: [1, 2]), 45),
                 new PlanLine(Svc(2, "Colour", 90, price: 65m, staff: [1, 2], requirements: [Staff(1, 0, 30), Staff(1, 70, 20)]), 90)],
                []),
            new Expected(1, 3, 0, 100m)
        },

        // 2. Healthcare & clinical: practitioner and treatment room.
        {
            new CategoryCase("HealthcareClinical", Config(resources: AllocationMode.Required),
                [new PlanLine(Svc(1, "Physio", 45, price: 55m, staff: [1], requirements: [Staff(), Needs(Room)]), 45)],
                [ResourceCalendarOf(1, Room, 1, false)]),
            new Expected(1, 1, 1, 55m)
        },

        // 3. Therapy & counselling: fixed-length session with one therapist, no room (online).
        {
            new CategoryCase("TherapyCounselling", Config(), [new PlanLine(Svc(1, "Session", 50, price: 70m, staff: [1]), 50)], []),
            new Expected(1, 1, 0, 70m)
        },

        // 4. Personal training & coaching: trainer and a small group.
        {
            new CategoryCase("PersonalTrainingCoaching", Config() with { GroupSessions = true, MaxGroupCapacity = 6 },
                [new PlanLine(Svc(1, "Small group", 60, price: 15m, capacity: 4, staff: [1]), 60)], [], Capacity: 4),
            new Expected(1, 1, 0, 15m)
        },

        // 5. Classes & group sessions: instructor and studio space with participant capacity.
        {
            new CategoryCase("ClassesGroupSessions", Config(resources: AllocationMode.Required) with { GroupSessions = true, MaxGroupCapacity = 30 },
                [new PlanLine(Svc(1, "Pilates", 55, price: 12m, capacity: 15, staff: [1], requirements: [Staff(), Needs(Studio)]), 55)],
                [ResourceCalendarOf(1, Studio, 20, false)], Capacity: 15),
            new Expected(1, 1, 1, 12m)
        },

        // 6. Education & lessons: instructor, variable lesson length.
        {
            new CategoryCase("EducationLessons", Config() with { VariableDuration = true, MinDurationMinutes = 60, MaxDurationMinutes = 120, DurationStepMinutes = 30 },
                [new PlanLine(Svc(1, "Driving lesson", 60, price: 38m, staff: [1]), 120)], []),
            new Expected(1, 1, 0, 38m)
        },

        // 7. Professional consultations: adviser charged by the hour.
        {
            new CategoryCase("ProfessionalConsultations", Config(),
                [new PlanLine(Svc(1, "Consultation", 90, PricingMode.PerHour, price: 120m, staff: [1]), 90)], []),
            new Expected(1, 1, 0, 240m)
        },

        // 8. Mobile & on-site: worker at the customer's address with travel either side.
        {
            new CategoryCase("MobileOnsite", Config(travel: 30) with { CustomerPremises = true },
                [new PlanLine(Svc(1, "Boiler service", 60, price: 90m, staff: [1]), 60)], []),
            new Expected(1, 1, 0, 90m, MinutesBlockedBeforeStart: 30)
        },

        // 9. Workshop & repairs: technician, a bay, and one unit of shared diagnostic equipment.
        {
            new CategoryCase("WorkshopRepairs", Config(buffers: true, resources: AllocationMode.Required),
                [new PlanLine(Svc(1, "Full service", 180, price: 220m, preparation: 15, staff: [1], requirements: [Staff(), Needs(Bay), Needs(Kit)]), 180)],
                [ResourceCalendarOf(1, Bay, 1, false), ResourceCalendarOf(2, Kit, 2, true)]),
            new Expected(1, 1, 2, 220m, MinutesBlockedBeforeStart: 15)
        },

        // 10. Property & viewings: agent, several attendees, travel between properties.
        {
            new CategoryCase("PropertyViewings", Config(travel: 15) with { GroupSessions = true, MaxGroupCapacity = 10, CustomerPremises = true },
                [new PlanLine(Svc(1, "Viewing", 30, PricingMode.Free, staff: [1], capacity: 6), 30)], [], Capacity: 6),
            new Expected(1, 1, 0, null, MinutesBlockedBeforeStart: 15)
        },

        // 11. Studio & creative: room by the hour, equipment, set-up and clean-up, optional engineer.
        {
            new CategoryCase("StudioCreative", Config(buffers: true, resources: AllocationMode.Required) with { StaffMode = AllocationMode.Optional },
                [new PlanLine(Svc(1, "Recording", 180, PricingMode.PerHour, price: 40m, preparation: 30, cleanup: 30, requirements: [Needs(Studio), Needs(Kit, 2)]), 180)],
                [ResourceCalendarOf(1, Studio, 1, false), ResourceCalendarOf(2, Kit, 4, true)]),
            new Expected(0, 0, 2, 120m, MinutesBlockedBeforeStart: 30)
        },

        // 12. Fittings & personal appointments: consultant and fitting room.
        {
            new CategoryCase("FittingsPersonal", Config(resources: AllocationMode.Required),
                [new PlanLine(Svc(1, "Fitting", 60, price: 0m, staff: [1], requirements: [Staff(), Needs(Room)]), 60)],
                [ResourceCalendarOf(1, Room, 1, false)]),
            new Expected(1, 1, 1, 0m)
        },

        // Rehearsal rooms (TEMPLATE_SCHEMA §6): no staff, room at its own hourly rate, musicians must fit the room.
        {
            new CategoryCase("RehearsalRooms", Config(buffers: true, resources: AllocationMode.Required) with { StaffMode = AllocationMode.None },
                [new PlanLine(Svc(1, "Room hire", 120, PricingMode.PerHour, price: null, cleanup: 15, requirements: [Needs(Space)]) with
                {
                    ResourceOptions = [new ServiceResourceOption(1, 18m), new ServiceResourceOption(2, 30m)],
                }, 150)],
                [ResourceCalendarOf(1, Space, 4, false), ResourceCalendarOf(2, Space, 10, false)], AttendeeCount: 5),
            new Expected(0, 0, 1, 90m)
        },
    };

    [Theory]
    [MemberData(nameof(Categories))]
    public void Every_category_books_through_the_same_engine(CategoryCase c, Expected expected)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(expected);
        var staff = new[] { Calendar(1), Calendar(2) };
        var context = Context(staff, c.Resources);
        var basis = Basis(c.Configuration, c.Lines, [1, 2], c.Resources, c.Capacity, c.AttendeeCount);
        var request = Request(Start, c.Lines[0].Details.Service.ServiceId, resources: c.NamedResources) with
        {
            Services = [.. c.Lines.Select(l => new BookingServiceLine(l.Details.Service.ServiceId, l.DurationMinutes))],
        };

        var plan = BookingPlanner.PlanAt(request, basis, context, Start, "Confirmed", null);

        Assert.Equal(expected.StaffPeople, plan.Staff.Select(s => s.OwnerId).Distinct().Count());
        Assert.Equal(expected.StaffAllocations, plan.Staff.Count);
        Assert.Equal(expected.ResourceAllocations, plan.Resources.Count);
        Assert.Equal(expected.Price, plan.PriceAmount);
        Assert.Equal(Start.AddMinutes(c.Lines.Sum(l => l.DurationMinutes)), plan.EndUtc);
        var earliest = plan.Staff.Concat(plan.Resources).Select(a => a.Block.Start).DefaultIfEmpty(Start).Min();
        Assert.Equal(expected.MinutesBlockedBeforeStart, (int)(Start - earliest).TotalMinutes);

        // Booking the same thing again at the same time must fail where capacity is exclusive, through the same code.
        var held = Context(staff, c.Resources,
            staffHeld: [.. plan.Staff.Select(s => new HeldAllocation(s.OwnerId, 1, 1, s.Block))],
            resourceHeld: [.. plan.Resources.Select(r => new HeldAllocation(r.OwnerId, 1, r.Quantity, r.Block))]);
        var staffOnlyWithTwoPeople = plan.Resources.Count == 0 && plan.Staff.Select(s => s.OwnerId).Distinct().Count() == 1 && c.Lines.All(l => l.Details.StaffIds.Count > 1);
        if (!staffOnlyWithTwoPeople && (plan.Staff.Count > 0 || plan.Resources.Any(r => !c.Resources.Single(x => x.ResourceId == r.OwnerId).IsPooled)))
        {
            Assert.Throws<DomainValidationException>(() => BookingPlanner.PlanAt(request, basis, held, Start, "Confirmed", null));
        }
    }

    [Fact]
    public void Rehearsal_rooms_refuse_more_musicians_than_the_named_room_holds()
    {
        var hire = Svc(1, "Room hire", 120, PricingMode.PerHour, price: 20m, requirements: [Needs(Space)]);
        var rooms = new[] { ResourceCalendarOf(1, Space, 4, false), ResourceCalendarOf(2, Space, 10, false) };
        var configuration = Config(resources: AllocationMode.Required) with { StaffMode = AllocationMode.None };
        var basis = Basis(configuration, [new PlanLine(hire, 120)], [], rooms, attendeeCount: 6);

        // "Any room" skips the small room; naming the small room is refused.
        var any = BookingPlanner.PlanAt(Request(Start, 1), basis, Context([], rooms), Start, "Confirmed", null);
        Assert.Equal(2, any.Resources.Single().OwnerId);
        var tooSmall = Assert.Throws<DomainValidationException>(() =>
            BookingPlanner.PlanAt(Request(Start, 1, resources: [1]), basis, Context([], rooms), Start, "Confirmed", null));
        Assert.Equal("Booking.ResourceUnavailable", tooSmall.ReasonCode);
    }

    [Fact]
    public void Optional_resources_are_used_when_free_and_skipped_when_not()
    {
        var service = Svc(1, "Massage", 60, staff: [1], requirements: [Staff(), Needs(Room)]);
        var rooms = new[] { ResourceCalendarOf(1, Room, 1, false) };
        var configuration = Config(resources: AllocationMode.Optional);
        var basis = Basis(configuration, [new PlanLine(service, 60)], [1], rooms);

        Assert.Single(BookingPlanner.PlanAt(Request(Start, 1), basis, Context([Calendar(1)], rooms), Start, "Confirmed", null).Resources);
        var roomTaken = Context([Calendar(1)], rooms, resourceHeld: [new HeldAllocation(1, 9, 1, new TimeRange(Start, Start.AddHours(1)))]);
        var plan = BookingPlanner.PlanAt(Request(Start, 1), basis, roomTaken, Start, "Confirmed", null);
        Assert.Empty(plan.Resources);
        Assert.Single(plan.Staff);
    }

    [Fact]
    public void Two_people_can_be_required_for_one_service()
    {
        var service = Svc(1, "Couples massage", 60, staff: [1, 2, 3], requirements: [Staff(2)]);
        var configuration = Config() with { MaxStaffPerBooking = 2 };
        var basis = Basis(configuration, [new PlanLine(service, 60)], [1, 2, 3]);
        var plan = BookingPlanner.PlanAt(Request(Start, 1), basis, Context([Calendar(1), Calendar(2), Calendar(3)]), Start, "Confirmed", null);
        Assert.Equal(2, plan.Staff.Select(s => s.OwnerId).Distinct().Count());
    }
}
