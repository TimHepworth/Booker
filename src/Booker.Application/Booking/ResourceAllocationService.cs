using Booker.Application.Management;
using Booker.Domain.Booking;
using Booker.Domain.Configuration;
using Booker.Domain.Exceptions;

namespace Booker.Application.Booking;

/// <summary>What the allocator needs besides the requirements and calendars.</summary>
public sealed record AllocationInput(
    BookingConfiguration Configuration,
    IReadOnlyList<PlanLine> Lines,
    IReadOnlyList<Resource> Resources,
    int? LocationId,
    string TimeZoneId,
    IReadOnlyList<int> RequestedStaffIds,
    IReadOnlyList<int> RequestedResourceIds,
    bool CheckWorkingHours,
    bool AllowStaffOverlap,
    int MinimumSpaceCapacity,
    IReadOnlyList<ResourceCombination>? Combinations = null);

/// <param name="Combined">The services (by sequence number) whose space is a combination of resources.</param>
public sealed record AllocationResult(IReadOnlyList<PlannedAllocation> Staff, IReadOnlyList<PlannedAllocation> Resources, IReadOnlySet<int> Combined);

/// <summary>
/// Chooses concrete staff and resources for the requirements (ARCHITECTURE §7.2), respecting who provides each
/// service, locations, working hours, time off, closures, existing bookings and capacity. Named staff and resources
/// are used first; "any" picks the least busy qualified staff member and the first suitable resource.
/// The same staff member (or team) serves every staff requirement of the booking, so a service with a gap in the
/// middle (for example processing time) keeps one person and frees them during the gap.
/// </summary>
public static class ResourceAllocationService
{
    public static AllocationResult Allocate(AllocationInput input, IReadOnlyList<BookingRequirement> requirements, AvailabilityContext context)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(requirements);
        ArgumentNullException.ThrowIfNull(context);

        var staff = AllocateStaff(input, requirements.Where(r => r.Kind == RequirementKind.Staff).ToList(), context);
        var combined = new HashSet<int>();
        var resources = AllocateResources(input, requirements.Where(r => r.Kind == RequirementKind.Resource).ToList(), context, combined);
        return new AllocationResult(staff, resources, combined);
    }

    private static List<PlannedAllocation> AllocateStaff(AllocationInput input, List<BookingRequirement> requirements, AvailabilityContext context)
    {
        var result = new List<PlannedAllocation>();
        if (requirements.Count == 0)
        {
            return result;
        }

        var teamSize = requirements.Max(r => r.Quantity);
        var qualified = QualifiedStaff(input, requirements);
        var day = new TimeRange(requirements.Min(r => r.Block.Start).Date, requirements.Max(r => r.Block.End).Date.AddDays(1));

        var named = input.RequestedStaffIds.Distinct().ToList();
        if (named.Any(id => !qualified.Contains(id)))
        {
            throw new DomainValidationException("Booking.StaffNotQualified");
        }

        if (named.Count < teamSize && !input.Configuration.AllowAnyStaff && named.Count > 0)
        {
            throw new DomainValidationException("Booking.StaffRequired");
        }

        var team = new List<int>();
        foreach (var id in named.Take(teamSize))
        {
            if (!StaffCanServe(input, requirements, context, id, result))
            {
                throw new DomainValidationException("Booking.StaffUnavailable");
            }

            team.Add(id);
        }

        if (team.Count < teamSize)
        {
            var candidates = qualified
                .Where(id => !team.Contains(id) && context.Staff.TryGetValue(id, out var s) && s.IsActive && s.IsBookable)
                .OrderBy(id => context.StaffLoad(id, day))
                .ThenBy(id => context.Staff[id].SortOrder)
                .ThenBy(id => id);
            foreach (var id in candidates)
            {
                if (team.Count == teamSize)
                {
                    break;
                }

                if (StaffCanServe(input, requirements, context, id, result))
                {
                    team.Add(id);
                }
            }
        }

        if (team.Count < teamSize)
        {
            if (requirements.All(r => r.IsOptional) && named.Count == 0)
            {
                return result;
            }

            throw new DomainValidationException("Booking.NoStaffAvailable");
        }

        foreach (var requirement in requirements)
        {
            foreach (var id in team.Take(requirement.Quantity))
            {
                result.Add(new PlannedAllocation(id, requirement.SequenceNo, 1, requirement.Span, requirement.Block));
            }
        }

        return result;
    }

    /// <summary>Staff who provide every service on the booking that needs staff.</summary>
    private static HashSet<int> QualifiedStaff(AllocationInput input, List<BookingRequirement> requirements)
    {
        HashSet<int>? qualified = null;
        foreach (var sequenceNo in requirements.Select(r => r.SequenceNo).Distinct())
        {
            var providers = input.Lines[sequenceNo - 1].Details.StaffOptions.Select(o => o.StaffId);
            if (qualified is null)
            {
                qualified = [.. providers];
            }
            else
            {
                qualified.IntersectWith(providers);
            }
        }

        return qualified ?? [];
    }

    private static bool StaffCanServe(
        AllocationInput input, List<BookingRequirement> requirements, AvailabilityContext context, int staffId, List<PlannedAllocation> tentative)
    {
        if (!context.Staff.TryGetValue(staffId, out var calendar) || !calendar.IsActive || !calendar.IsBookable)
        {
            return false;
        }

        if (!context.StaffCanWorkAt(staffId, input.LocationId))
        {
            return false;
        }

        foreach (var requirement in requirements)
        {
            if (input.CheckWorkingHours && !context.StaffWorks(staffId, requirement.Span, input.TimeZoneId))
            {
                return false;
            }

            if (!input.AllowStaffOverlap && !context.StaffFree(staffId, requirement.Block, tentative))
            {
                return false;
            }
        }

        return true;
    }

    private static List<PlannedAllocation> AllocateResources(
        AllocationInput input, List<BookingRequirement> requirements, AvailabilityContext context, HashSet<int> combined)
    {
        var result = new List<PlannedAllocation>();
        foreach (var requirement in requirements)
        {
            var allocated = TryAllocate(input, requirement, context, result);
            if (allocated is null && TryCombination(input, requirement, context, result) is { } combination)
            {
                allocated = combination;
                combined.Add(requirement.SequenceNo);
            }

            if (allocated is null)
            {
                if (requirement.IsOptional)
                {
                    continue;
                }

                throw new DomainValidationException(
                    input.RequestedResourceIds.Count > 0 ? "Booking.ResourceUnavailable" : "Booking.NoResourceAvailable");
            }

            result.AddRange(allocated);
        }

        return result;
    }

    private static List<PlannedAllocation>? TryAllocate(
        AllocationInput input, BookingRequirement requirement, AvailabilityContext context, List<PlannedAllocation> tentative)
    {
        var options = input.Lines[requirement.SequenceNo - 1].Details.ResourceOptions;
        var candidates = input.Resources
            .Where(r => r.ResourceTypeId == requirement.ResourceTypeId && r.IsActive && r.IsBookable)
            .Where(r => r.LocationId is null || input.LocationId is null || r.LocationId == input.LocationId)
            .Where(r => options.Count == 0 || options.Any(o => o.ResourceId == r.ResourceId))
            .Where(r => context.Resources.ContainsKey(r.ResourceId))
            .ToList();

        // Resources named for this type are the only ones used for it; otherwise any suitable one, in the business's order.
        var named = input.RequestedResourceIds.ToHashSet();
        if (candidates.Any(r => named.Contains(r.ResourceId)))
        {
            candidates = [.. candidates.Where(r => named.Contains(r.ResourceId))];
        }

        var ordered = candidates.OrderBy(r => r.SortOrder).ThenBy(r => r.ResourceId);

        var chosen = new List<PlannedAllocation>();
        var needed = requirement.Quantity;
        foreach (var resource in ordered)
        {
            var calendar = context.Resources[resource.ResourceId];
            if (!calendar.IsPooled && calendar.Capacity < input.MinimumSpaceCapacity)
            {
                continue;
            }

            if (input.CheckWorkingHours && !context.ResourceAvailable(resource.ResourceId, requirement.Span, input.TimeZoneId))
            {
                continue;
            }

            var spare = context.ResourceSpare(resource.ResourceId, requirement.Block, tentative.Concat(chosen));
            var take = Math.Min(spare, calendar.IsPooled ? needed : 1);
            if (take <= 0)
            {
                continue;
            }

            chosen.Add(new PlannedAllocation(resource.ResourceId, requirement.SequenceNo, take, requirement.Span, requirement.Block));
            needed -= take;
            if (needed == 0)
            {
                return chosen;
            }
        }

        return null;
    }

    /// <summary>
    /// When no single space will do (all taken, or none big enough for the party), a combination of spaces of the
    /// right type that are all free can be booked together, smallest first. Only where the business allows
    /// combinations, only for a requirement of one space, and with named resources only a combination made of them.
    /// </summary>
    private static List<PlannedAllocation>? TryCombination(
        AllocationInput input, BookingRequirement requirement, AvailabilityContext context, List<PlannedAllocation> tentative)
    {
        if (!input.Configuration.AllowResourceCombinations || input.Combinations is not { Count: > 0 } combinations || requirement.Quantity != 1)
        {
            return null;
        }

        var options = input.Lines[requirement.SequenceNo - 1].Details.ResourceOptions;
        var named = input.RequestedResourceIds.ToHashSet();
        var usable = input.Resources
            .Where(r => r.ResourceTypeId == requirement.ResourceTypeId && r.IsActive && r.IsBookable)
            .Where(r => r.LocationId is null || input.LocationId is null || r.LocationId == input.LocationId)
            .Where(r => options.Count == 0 || options.Any(o => o.ResourceId == r.ResourceId))
            .Where(r => context.Resources.TryGetValue(r.ResourceId, out var calendar) && !calendar.IsPooled)
            .Select(r => r.ResourceId)
            .ToHashSet();
        var namesThisType = named.Overlaps(usable);

        var ordered = combinations
            .Where(c => c.IsActive && c.ResourceTypeId == requirement.ResourceTypeId && c.ResourceIds.Count > 1 && c.ResourceIds.All(usable.Contains))
            .Where(c => !namesThisType || c.ResourceIds.All(named.Contains))
            .OrderBy(c => c.ResourceIds.Sum(id => context.Resources[id].Capacity))
            .ThenBy(c => c.SortOrder)
            .ThenBy(c => c.ResourceCombinationId);

        foreach (var combination in ordered)
        {
            if (combination.ResourceIds.Sum(id => context.Resources[id].Capacity) < input.MinimumSpaceCapacity)
            {
                continue;
            }

            var free = combination.ResourceIds.All(id =>
                (!input.CheckWorkingHours || context.ResourceAvailable(id, requirement.Span, input.TimeZoneId))
                && context.ResourceSpare(id, requirement.Block, tentative) >= 1);
            if (free)
            {
                return [.. combination.ResourceIds.Order().Select(id => new PlannedAllocation(id, requirement.SequenceNo, 1, requirement.Span, requirement.Block))];
            }
        }

        return null;
    }
}
