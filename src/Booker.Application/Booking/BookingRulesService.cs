using Booker.Application.Configuration;
using Booker.Application.Management;
using Booker.Domain.Configuration;
using Booker.Domain.Exceptions;

namespace Booker.Application.Booking;

/// <summary>
/// Validates a booking against the business's configuration (ARCHITECTURE §7.2, spec §15): notice periods,
/// durations, capacity, attendees, recipients, fields and statuses. Throws <see cref="DomainValidationException"/>
/// with a stable reason code ("Booking.*") that the web layer localises. Generic: it reads only configuration.
/// </summary>
public static class BookingRulesService
{
    public static void ValidateShape(BookingRequest request, BookingConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(configuration);
        var isStaff = request.Source.IsStaffLike();

        if (request.Services.Count == 0)
        {
            throw new DomainValidationException("Booking.ServiceRequired");
        }

        if (request.Services.Count > Math.Max(1, configuration.MaxServicesPerBooking))
        {
            throw new DomainValidationException("Booking.TooManyServices");
        }

        if (request.IgnoreWorkingHours && !isStaff)
        {
            throw new DomainValidationException("Booking.NotAllowed");
        }

        if (request.StaffIds.Count > 0 && configuration.StaffMode == AllocationMode.None)
        {
            throw new DomainValidationException("Booking.StaffNotUsed");
        }

        if (request.StaffIds.Distinct().Count() > configuration.MaxStaffPerBooking)
        {
            throw new DomainValidationException("Booking.TooManyStaff");
        }

        if (request.ResourceIds.Count > 0 && configuration.ResourceMode == AllocationMode.None)
        {
            throw new DomainValidationException("Booking.ResourcesNotUsed");
        }

        if (!isStaff && configuration.StaffMode == AllocationMode.Required && !configuration.AllowAnyStaff && request.StaffIds.Count == 0)
        {
            throw new DomainValidationException("Booking.StaffRequired");
        }

        if (!isStaff && configuration.ResourceMode == AllocationMode.Required && !configuration.AllowAnyResource && request.ResourceIds.Count == 0)
        {
            throw new DomainValidationException("Booking.ResourceRequired");
        }

        ValidateAttendees(request.Attendees, configuration, isStaff);
    }

    public static void ValidateAttendees(IReadOnlyList<BookingAttendee> attendees, BookingConfiguration configuration, bool isStaff)
    {
        ArgumentNullException.ThrowIfNull(attendees);
        ArgumentNullException.ThrowIfNull(configuration);
        foreach (var attendee in attendees)
        {
            if (attendee.Places < 1 || (attendee.Places > 1 && !configuration.AllowMultiplePlaces && !isStaff))
            {
                throw new DomainValidationException("Booking.PlacesInvalid");
            }

            if (configuration.RecipientRequired && attendee.ServiceRecipientId is null)
            {
                throw new DomainValidationException("Booking.RecipientRequired");
            }

            if (!configuration.UsesRecipients && attendee.ServiceRecipientId is not null)
            {
                throw new DomainValidationException("Booking.RecipientsNotUsed");
            }
        }

        if (attendees.Select(a => a.CustomerId).Distinct().Count() != attendees.Count)
        {
            throw new DomainValidationException("Booking.DuplicateAttendee");
        }
    }

    /// <summary>Notice and advance limits apply to bookings made by customers; staff may book at any time.</summary>
    public static void ValidateTiming(BookingSource source, DateTime startUtc, DateTime nowUtc, BookingConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (source != BookingSource.Public)
        {
            return;
        }

        if (startUtc < nowUtc.AddMinutes(configuration.MinNoticeMinutes))
        {
            throw new DomainValidationException("Booking.TooSoon");
        }

        if (startUtc > nowUtc.AddDays(configuration.MaxAdvanceDays))
        {
            throw new DomainValidationException("Booking.TooFarAhead");
        }
    }

    /// <summary>The duration a service will run for. Customers may choose it only where the business allows.</summary>
    public static int Duration(BookingConfiguration configuration, Service service, int? requested, BookingSource source)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(service);
        var duration = requested ?? service.DurationMinutes;
        if (duration == service.DurationMinutes)
        {
            return duration;
        }

        var isStaff = source.IsStaffLike();
        bool valid;
        if (configuration.VariableDuration && (isStaff || configuration.CustomerSelectsDuration))
        {
            valid = duration >= configuration.MinDurationMinutes && duration <= configuration.MaxDurationMinutes
                && (duration - configuration.MinDurationMinutes) % Math.Max(1, configuration.DurationStepMinutes) == 0;
        }
        else
        {
            // Staff can lengthen or shorten an appointment in the diary in five-minute steps.
            valid = isStaff && duration is >= 5 and <= 1440 && duration % 5 == 0;
        }

        return valid ? duration : throw new DomainValidationException("Booking.DurationInvalid");
    }

    /// <summary>Places on the appointment: one, or more for a group session when the business runs them.</summary>
    /// <param name="probe">An availability search before the customer is known: no attendee is needed yet.</param>
    public static int Capacity(
        BookingConfiguration configuration, int? requested, IReadOnlyList<PlanLine> lines, IReadOnlyList<BookingAttendee> attendees, bool probe = false)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(attendees);
        var capacity = requested ?? (configuration.GroupSessions ? lines.Max(l => l.Details.Service.Capacity) : 1);

        if (capacity < 1 || (capacity > 1 && !configuration.GroupSessions))
        {
            throw new DomainValidationException("Booking.CapacityInvalid");
        }

        if (configuration.GroupSessions && capacity > configuration.MaxGroupCapacity)
        {
            throw new DomainValidationException("Booking.CapacityInvalid");
        }

        if (attendees.Sum(a => a.Places) > capacity)
        {
            throw new DomainValidationException("Booking.TooManyPlaces");
        }

        // A one-to-one appointment is always for someone; a group session can be created empty and filled later.
        if (capacity == 1 && attendees.Count == 0 && !probe)
        {
            throw new DomainValidationException("Booking.CustomerRequired");
        }

        return capacity;
    }

    public static void ValidateSubStatus(BookingConfiguration configuration, string status, string? subStatus)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (subStatus is not null && (!configuration.SubStatuses.TryGetValue(subStatus, out var baseStatus) || baseStatus != status))
        {
            throw new DomainValidationException("Booking.SubStatusInvalid");
        }
    }

    /// <summary>
    /// Validates appointment field values against the business's field definitions. Returns the attendee count
    /// when a number field is marked as counting attendees (TEMPLATE_SCHEMA §3.7), else null.
    /// </summary>
    public static int? ValidateFields(IReadOnlyList<CustomFieldDefinition> definitions, IReadOnlyList<CustomFieldValue> values, BookingSource source)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        ArgumentNullException.ThrowIfNull(values);
        var active = definitions.Where(d => d.Entity == FieldEntity.Appointment && d.IsActive).ToDictionary(d => d.CustomFieldDefinitionId);
        if (values.Any(v => !active.ContainsKey(v.CustomFieldDefinitionId)))
        {
            throw new DomainValidationException("Booking.FieldInvalid");
        }

        int? attendeeCount = null;
        foreach (var definition in active.Values)
        {
            var value = values.FirstOrDefault(v => v.CustomFieldDefinitionId == definition.CustomFieldDefinitionId);
            var isEmpty = value is null || (value.Text is null && value.Number is null && value.Date is null && value.Flag is null && value.OptionKey is null);
            var asked = source.IsStaffLike() || definition.ShowInPublicBooking;
            if (isEmpty)
            {
                if (definition.IsRequired && asked)
                {
                    throw new DomainValidationException("Booking.FieldRequired");
                }

                continue;
            }

            if (definition.DataType == FieldDataType.Number)
            {
                if (value!.Number is not { } number
                    || (definition.MinValue is { } min && number < min)
                    || (definition.MaxValue is { } max && number > max))
                {
                    throw new DomainValidationException("Booking.FieldInvalid");
                }

                if (definition.CountsAsAttendees)
                {
                    if (number != decimal.Truncate(number) || number < 1)
                    {
                        throw new DomainValidationException("Booking.FieldInvalid");
                    }

                    attendeeCount = (int)number;
                }
            }
            else if (definition.MaxLength is { } maxLength && value!.Text is { } text && text.Length > maxLength)
            {
                throw new DomainValidationException("Booking.FieldInvalid");
            }
        }

        return attendeeCount;
    }
}
