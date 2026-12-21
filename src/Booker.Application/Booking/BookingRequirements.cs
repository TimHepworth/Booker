using Booker.Application.Management;
using Booker.Domain.Booking;
using Booker.Domain.Configuration;

namespace Booker.Application.Booking;

/// <summary>
/// One thing a booking must hold (ARCHITECTURE §7.3): staff, or a number of resources of a type, for a span of
/// the appointment, blocking a wider span that includes preparation, clean-up and travel.
/// </summary>
public sealed record BookingRequirement(
    RequirementKind Kind, int SequenceNo, int? ResourceTypeId, int Quantity, TimeRange Span, TimeRange Block, bool IsOptional);

/// <summary>A service on the booking with the duration it will run for.</summary>
public sealed record PlanLine(ServiceDetails Details, int DurationMinutes);

/// <summary>
/// Turns services into a timeline and a list of requirements. Pure and generic: the five diary behaviours
/// (staff, group, resource, location, hybrid) are combinations of requirement kinds and capabilities, not code paths.
/// </summary>
public static class BookingRequirementBuilder
{
    public static (IReadOnlyList<PlannedService> Services, IReadOnlyList<BookingRequirement> Requirements) Build(
        BookingConfiguration configuration, DateTime startUtc, IReadOnlyList<PlanLine> lines)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(lines);
        var services = new List<PlannedService>(lines.Count);
        var requirements = new List<BookingRequirement>();
        var offset = 0;

        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var service = line.Details.Service;
            var sequenceNo = i + 1;
            var preparation = configuration.UsesBuffers ? service.PreparationMinutes : 0;
            var cleanup = configuration.UsesBuffers ? service.CleanupMinutes : 0;

            // Services run one after another (or side by side, when the business says so); the first service's
            // preparation and the last one's clean-up are outside the appointment, buffers between services are held
            // around each service.
            services.Add(new PlannedService(sequenceNo, service.ServiceId, service.Name, offset, line.DurationMinutes, preparation, cleanup,
                service.PricingMode, null));

            var lineStart = startUtc.AddMinutes(offset);
            var lineEnd = lineStart.AddMinutes(line.DurationMinutes);

            foreach (var requirement in Requirements(configuration, line.Details))
            {
                var spanStart = lineStart.AddMinutes(Math.Min(requirement.OffsetMinutes, line.DurationMinutes - 5));
                var spanEnd = requirement.DurationMinutes is { } held ? spanStart.AddMinutes(held) : lineEnd;
                if (spanEnd > lineEnd || spanEnd <= spanStart)
                {
                    spanEnd = lineEnd;
                }

                var travel = requirement.Kind == RequirementKind.Staff ? configuration.TravelMinutes : 0;
                var blockStart = spanStart.AddMinutes(-(spanStart == lineStart ? preparation : 0) - travel);
                var blockEnd = spanEnd.AddMinutes((spanEnd == lineEnd ? cleanup : 0) + travel);

                var optional = requirement.Kind == RequirementKind.Resource
                    ? configuration.ResourceMode == AllocationMode.Optional
                    : configuration.StaffMode == AllocationMode.Optional;
                requirements.Add(new BookingRequirement(requirement.Kind, sequenceNo, requirement.ResourceTypeId, requirement.Quantity,
                    new TimeRange(spanStart, spanEnd), new TimeRange(blockStart, blockEnd), optional));
            }

            // Services that run at the same time all start with the appointment.
            if (configuration.ServicesSequential)
            {
                offset += line.DurationMinutes;
            }
        }

        return (services, requirements);
    }

    /// <summary>How long the appointment lasts: the services back to back, or the longest when they run together.</summary>
    public static int LengthMinutes(BookingConfiguration configuration, IReadOnlyList<PlanLine> lines)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(lines);
        return configuration.ServicesSequential ? lines.Sum(l => l.DurationMinutes) : lines.Max(l => l.DurationMinutes);
    }

    /// <summary>The service's requirements as the business's capabilities allow them.</summary>
    private static IEnumerable<ServiceRequirement> Requirements(BookingConfiguration configuration, ServiceDetails details)
    {
        var staff = details.Requirements.Where(r => r.Kind == RequirementKind.Staff).ToList();
        if (configuration.StaffMode != AllocationMode.None)
        {
            if (staff.Count == 0 && configuration.StaffMode == AllocationMode.Required)
            {
                // Staff allocation is required by the business's configuration: every service needs someone.
                yield return new ServiceRequirement(RequirementKind.Staff, null, 1);
            }

            foreach (var requirement in staff)
            {
                yield return requirement with { Quantity = Math.Min(requirement.Quantity, configuration.MaxStaffPerBooking) };
            }
        }

        if (configuration.ResourceMode != AllocationMode.None)
        {
            foreach (var requirement in details.Requirements.Where(r => r.Kind == RequirementKind.Resource))
            {
                yield return requirement;
            }
        }
    }
}
