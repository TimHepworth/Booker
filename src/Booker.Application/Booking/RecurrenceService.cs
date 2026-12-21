using Booker.Application.Abstractions;
using Booker.Application.Configuration;
using Booker.Application.Management;
using Booker.Domain.Booking;
using Booker.Domain.Configuration;
using Booker.Domain.Exceptions;

namespace Booker.Application.Booking;

/// <summary>
/// Recurring appointments (ARCHITECTURE §7.9, spec §15). A rule is stored in local wall-clock time; its occurrences
/// are ordinary appointments booked one at a time through <see cref="AppointmentBookingService"/>, so each gets the
/// same checks as any booking, up to a rolling horizon. A date that cannot be booked is recorded as a Conflict
/// exception with its reason, never dropped silently; staff can then skip it or book it at another time.
/// "This and following" splits the series into a new rule. Generic: frequencies, limits and the horizon come from
/// the business's configuration.
/// </summary>
public sealed class RecurrenceService(
    IBookingConfigurationProvider configurations,
    AppointmentBookingService booking,
    IAppointmentRepository appointments,
    IAppointmentStatusRepository statuses,
    IRecurrenceRepository recurrences,
    ISchedulePeriodRepository periods,
    ICustomFieldRepository customFields,
    IUnitOfWork unitOfWork,
    TimeProvider clock)
{
    /// <summary>The most occurrences created in one go (ARCHITECTURE §7.9); the horizon job creates the rest later.</summary>
    public const int BatchSize = 52;

    /// <summary>
    /// Books the first appointment and stores the rule in one transaction, then creates the following occurrences up
    /// to the horizon. The first appointment must be bookable; later dates that are not are reported as conflicts.
    /// </summary>
    public async Task<RecurrenceResult> CreateSeriesAsync(BookingRequest first, RecurrenceRequest recurrence, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(recurrence);
        var configuration = await configurations.GetAsync(first.TenantId, cancellationToken).ConfigureAwait(false);
        ValidateRequest(configuration, recurrence);
        var period = await PeriodAsync(first.TenantId, configuration, recurrence.SchedulePeriodId, cancellationToken).ConfigureAwait(false);

        var (ruleId, occurrence) = await unitOfWork.InTransactionAsync(async ct =>
        {
            var created = await booking.CreateAsync(first, ct).ConfigureAwait(false);
            var zone = created.Plan.TimeZoneId;
            var local = BookingClock.ToLocal(created.Plan.StartUtc, zone);
            var date = DateOnly.FromDateTime(local);
            var end = recurrence.EndLocalDate;
            if (period is not null)
            {
                if (date < period.StartLocalDate || date > period.EndLocalDate)
                {
                    throw new DomainValidationException("Recurrence.OutsidePeriod");
                }

                end = end is null || end > period.EndLocalDate ? period.EndLocalDate : end;
            }

            var pattern = new RecurrencePattern(recurrence.Frequency, recurrence.Interval, date, TimeOnly.FromDateTime(local), recurrence.WeekdayMask,
                recurrence.DayOfMonth, end, recurrence.Count ?? configuration.MaxOccurrences);
            if (pattern.Problem() is { } problem)
            {
                throw new DomainValidationException(problem);
            }

            if (pattern.Dates().First().Date != date)
            {
                throw new DomainValidationException("Recurrence.StartNotInPattern");
            }

            var id = await recurrences.CreateRuleAsync(first.TenantId, first.ActorUserId, pattern, zone, period?.SchedulePeriodId,
                configuration.RecurrenceHorizonWeeks, created.AppointmentId, null, ct).ConfigureAwait(false);
            await recurrences.AttachAsync(first.TenantId, id, created.AppointmentId, date, ct).ConfigureAwait(false);
            return (id, new RecurrenceOccurrence(created.AppointmentId, date, created.Plan.StartUtc, created.Plan.StatusCode));
        }, cancellationToken).ConfigureAwait(false);

        var more = await MaterialiseAsync(first.TenantId, first.ActorUserId, ruleId, cancellationToken).ConfigureAwait(false);
        return more with { Created = [occurrence, .. more.Created] };
    }

    /// <summary>
    /// Creates the series' occurrences from where it stopped up to its horizon (today plus the horizon weeks, in the
    /// series' time zone), at most <see cref="BatchSize"/> at a time. Each occurrence is its own transaction, so one
    /// that cannot be booked does not undo the others; it is recorded as a Conflict. Does nothing once the business
    /// has turned recurrence off.
    /// </summary>
    public async Task<RecurrenceResult> MaterialiseAsync(int tenantId, long? actorUserId, long recurrenceRuleId, CancellationToken cancellationToken = default)
    {
        var series = await recurrences.GetAsync(tenantId, recurrenceRuleId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException();
        var rule = series.Rule;
        var configuration = await configurations.GetAsync(tenantId, cancellationToken).ConfigureAwait(false);
        if (!rule.IsActive || !configuration.Recurrence)
        {
            return new RecurrenceResult(recurrenceRuleId, [], []);
        }

        var today = DateOnly.FromDateTime(BookingClock.ToLocal(clock.GetUtcNow().UtcDateTime, rule.TimeZoneId));
        var horizon = today.AddDays(rule.HorizonWeeks * 7);
        var from = rule.MaterialisedUntil.AddDays(1);
        var taken = series.Occurrences.Select(o => o.OccurrenceDate).Concat(series.Exceptions.Select(e => e.Date)).ToHashSet();
        var template = await RequestFromAsync(tenantId, actorUserId, rule.TemplateAppointmentId, cancellationToken).ConfigureAwait(false);

        var created = new List<RecurrenceOccurrence>();
        var conflicts = new List<RecurrenceExceptionRecord>();
        var reached = rule.MaterialisedUntil;
        var complete = true;
        var attempts = 0;
        foreach (var (_, date) in rule.Pattern.Dates())
        {
            if (date < from)
            {
                continue;
            }

            if (date > horizon || attempts == BatchSize)
            {
                complete = false;
                break;
            }

            if (!taken.Contains(date))
            {
                attempts++;
                var outcome = await BookDateAsync(tenantId, rule, template, date, rule.Pattern.StartUtc(date, rule.TimeZoneId), cancellationToken).ConfigureAwait(false);
                if (outcome.Occurrence is { } occurrence)
                {
                    created.Add(occurrence);
                }
                else if (outcome.Conflict is { } conflict)
                {
                    conflicts.Add(conflict);
                }
            }

            reached = date;
        }

        var until = complete ? (reached > horizon ? reached : horizon) : reached;
        await recurrences.SetMaterialisedAsync(tenantId, recurrenceRuleId, until, complete, cancellationToken).ConfigureAwait(false);
        return new RecurrenceResult(recurrenceRuleId, created, conflicts);
    }

    public Task<RecurrenceSeries?> GetSeriesAsync(int tenantId, long recurrenceRuleId, CancellationToken cancellationToken = default) =>
        recurrences.GetAsync(tenantId, recurrenceRuleId, cancellationToken);

    /// <summary>
    /// "This and following": moves this occurrence (and optionally changes its length, staff or resources), ends the
    /// series the day before it, cancels the later occurrences and starts a new series from this one at its new day
    /// and time, then creates the new series' occurrences.
    /// </summary>
    public async Task<RecurrenceResult> ChangeThisAndFollowingAsync(
        int tenantId, long? actorUserId, long appointmentId, byte[] expectedRowVersion, DateTime newStartUtc, int? newDurationMinutes = null,
        IReadOnlyList<int>? staffIds = null, IReadOnlyList<int>? resourceIds = null, CancellationToken cancellationToken = default)
    {
        var (existing, series) = await SeriesOfAsync(tenantId, appointmentId, cancellationToken).ConfigureAwait(false);
        var rule = series.Rule;
        var oldDate = existing.Appointment.OccurrenceLocalDate!.Value;
        var index = rule.Pattern.Dates().FirstOrDefault(d => d.Date == oldDate).Index;
        if (index == 0)
        {
            throw new DomainValidationException("Recurrence.NotInSeries");
        }

        var newRuleId = await unitOfWork.InTransactionAsync(async ct =>
        {
            await booking.RescheduleAsync(tenantId, actorUserId, appointmentId, expectedRowVersion, newStartUtc, newDurationMinutes,
                staffIds: staffIds, resourceIds: resourceIds, cancellationToken: ct).ConfigureAwait(false);

            var moved = await appointments.GetAsync(tenantId, appointmentId, ct).ConfigureAwait(false) ?? throw new NotFoundException();
            var local = BookingClock.ToLocal(moved.Appointment.StartUtc, rule.TimeZoneId);
            var newDate = DateOnly.FromDateTime(local);
            var pattern = rule.Pattern with
            {
                StartDate = newDate,
                StartTime = TimeOnly.FromDateTime(local),
                WeekdayMask = MovedMask(rule.Pattern, oldDate, newDate),
                DayOfMonth = rule.Pattern.DayOfMonth is null ? null : newDate.Day,
                Count = rule.Pattern.Count - index + 1,
                EndDate = rule.Pattern.EndDate is { } end && end < newDate ? newDate : rule.Pattern.EndDate,
            };

            var id = await recurrences.CreateRuleAsync(tenantId, actorUserId, pattern, rule.TimeZoneId, rule.SchedulePeriodId, rule.HorizonWeeks,
                appointmentId, rule.RecurrenceRuleId, ct).ConfigureAwait(false);
            await recurrences.EndAsync(tenantId, actorUserId, rule.RecurrenceRuleId, oldDate.AddDays(-1), ct).ConfigureAwait(false);
            await recurrences.AttachAsync(tenantId, id, appointmentId, newDate, ct).ConfigureAwait(false);
            await CancelOccurrencesAsync(tenantId, actorUserId, series, o => o.OccurrenceDate > oldDate && o.AppointmentId != appointmentId, ct).ConfigureAwait(false);
            return id;
        }, cancellationToken).ConfigureAwait(false);

        return await MaterialiseAsync(tenantId, actorUserId, newRuleId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>"Cancel this and following": ends the series the day before this occurrence and cancels it and every later one.</summary>
    public async Task CancelThisAndFollowingAsync(int tenantId, long? actorUserId, long appointmentId, string? reason = null, CancellationToken cancellationToken = default)
    {
        var (existing, series) = await SeriesOfAsync(tenantId, appointmentId, cancellationToken).ConfigureAwait(false);
        var date = existing.Appointment.OccurrenceLocalDate!.Value;
        await unitOfWork.InTransactionAsync(async ct =>
        {
            await recurrences.EndAsync(tenantId, actorUserId, series.Rule.RecurrenceRuleId, date.AddDays(-1), ct).ConfigureAwait(false);
            await CancelOccurrencesAsync(tenantId, actorUserId, series, o => o.OccurrenceDate >= date, ct, reason).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Leaves a date of the series without an appointment (for a date that could not be booked).</summary>
    public async Task SkipDateAsync(int tenantId, long? actorUserId, long recurrenceRuleId, DateOnly date, CancellationToken cancellationToken = default)
    {
        var series = await recurrences.GetAsync(tenantId, recurrenceRuleId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException();
        if (series.Occurrences.Any(o => o.OccurrenceDate == date) || !series.Rule.Pattern.Dates().Any(d => d.Date == date))
        {
            throw new DomainValidationException("Recurrence.DateInvalid");
        }

        await recurrences.SetExceptionAsync(tenantId, actorUserId, recurrenceRuleId, date, "Skipped", null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Books a date of the series that could not be booked at its usual time at another time ("choose another time").</summary>
    public async Task<RecurrenceOccurrence> BookDateAtAsync(
        int tenantId, long? actorUserId, long recurrenceRuleId, DateOnly date, DateTime startUtc, CancellationToken cancellationToken = default)
    {
        var series = await recurrences.GetAsync(tenantId, recurrenceRuleId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException();
        if (series.Occurrences.Any(o => o.OccurrenceDate == date) || !series.Rule.Pattern.Dates().Any(d => d.Date == date))
        {
            throw new DomainValidationException("Recurrence.DateInvalid");
        }

        var template = await RequestFromAsync(tenantId, actorUserId, series.Rule.TemplateAppointmentId, cancellationToken).ConfigureAwait(false);
        return await unitOfWork.InTransactionAsync(async ct =>
        {
            var created = await booking.CreateAsync(template with { StartUtc = startUtc }, ct).ConfigureAwait(false);
            await recurrences.AttachAsync(tenantId, recurrenceRuleId, created.AppointmentId, date, ct).ConfigureAwait(false);
            return new RecurrenceOccurrence(created.AppointmentId, date, created.Plan.StartUtc, created.Plan.StatusCode);
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task<(RecurrenceOccurrence? Occurrence, RecurrenceExceptionRecord? Conflict)> BookDateAsync(
        int tenantId, RecurrenceRule rule, BookingRequest template, DateOnly date, DateTime startUtc, CancellationToken cancellationToken)
    {
        try
        {
            var occurrence = await unitOfWork.InTransactionAsync(async ct =>
            {
                var created = await booking.CreateAsync(template with { StartUtc = startUtc }, ct).ConfigureAwait(false);
                await recurrences.AttachAsync(tenantId, rule.RecurrenceRuleId, created.AppointmentId, date, ct).ConfigureAwait(false);
                return new RecurrenceOccurrence(created.AppointmentId, date, created.Plan.StartUtc, created.Plan.StatusCode);
            }, cancellationToken).ConfigureAwait(false);
            return (occurrence, null);
        }
        catch (DuplicateKeyException)
        {
            // Another run created this date at the same moment; its appointment stands.
            return (null, null);
        }
        catch (BookerException exception) when (exception is DomainValidationException or BookingConflictException or CapacityExceededException)
        {
            var reason = exception is BookingConflictException conflict ? "Booking.Conflict." + conflict.OwnerKind : exception.ReasonCode;
            await recurrences.SetExceptionAsync(tenantId, null, rule.RecurrenceRuleId, date, "Conflict", reason, cancellationToken).ConfigureAwait(false);
            return (null, new RecurrenceExceptionRecord(date, "Conflict", reason));
        }
    }

    private async Task CancelOccurrencesAsync(
        int tenantId, long? actorUserId, RecurrenceSeries series, Func<RecurrenceOccurrence, bool> which, CancellationToken cancellationToken,
        string? reason = "Series.Changed")
    {
        var catalogue = await statuses.GetCatalogueAsync(cancellationToken).ConfigureAwait(false);
        foreach (var occurrence in series.Occurrences.Where(which))
        {
            if (catalogue.Find(occurrence.StatusCode) is { IsTerminal: false })
            {
                await booking.CancelAsync(tenantId, actorUserId, occurrence.AppointmentId, null, reason, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task<(AppointmentDetails Appointment, RecurrenceSeries Series)> SeriesOfAsync(int tenantId, long appointmentId, CancellationToken cancellationToken)
    {
        var configuration = await configurations.GetAsync(tenantId, cancellationToken).ConfigureAwait(false);
        if (!configuration.Recurrence)
        {
            throw new DomainValidationException("Recurrence.Disabled");
        }

        var existing = await appointments.GetAsync(tenantId, appointmentId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException();
        if (existing.Appointment.RecurrenceRuleId is not { } ruleId || existing.Appointment.OccurrenceLocalDate is null)
        {
            throw new DomainValidationException("Recurrence.NotInSeries");
        }

        var series = await recurrences.GetAsync(tenantId, ruleId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException();
        return (existing, series);
    }

    /// <summary>A booking request that copies an appointment (services and lengths, staff, resources, attendees, fields).</summary>
    private async Task<BookingRequest> RequestFromAsync(int tenantId, long? actorUserId, long appointmentId, CancellationToken cancellationToken)
    {
        var template = await appointments.GetAsync(tenantId, appointmentId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException();
        var fields = await customFields.ListValuesAsync(tenantId, FieldEntity.Appointment, appointmentId, cancellationToken).ConfigureAwait(false);
        var appointment = template.Appointment;
        return new BookingRequest
        {
            TenantId = tenantId,
            ActorUserId = actorUserId,
            // A customer's series stays a customer booking; otherwise the acting member books it, or, from the
            // horizon job with nobody acting, the Recurrence source.
            Source = appointment.Source == BookingSource.Public ? BookingSource.Public : actorUserId is null ? BookingSource.Recurrence : BookingSource.Staff,
            StartUtc = appointment.StartUtc,
            Services = [.. template.Services.Select(s => new BookingServiceLine(s.ServiceId, s.DurationMinutes))],
            Attendees = [.. template.ActiveAttendees.Select(a => new BookingAttendee(a.CustomerId, a.ServiceRecipientId, a.Places))],
            StaffIds = [.. template.Staff.Select(s => s.OwnerId).Distinct()],
            ResourceIds = [.. template.Resources.Select(r => r.OwnerId).Distinct()],
            LocationId = appointment.LocationId,
            AddressId = appointment.AddressId,
            Capacity = appointment.Capacity,
            SubStatusCode = null,
            Title = appointment.Title,
            InternalNotes = appointment.InternalNotes,
            FieldValues = fields,
        };
    }

    private static void ValidateRequest(BookingConfiguration configuration, RecurrenceRequest recurrence)
    {
        if (!configuration.Recurrence)
        {
            throw new DomainValidationException("Recurrence.Disabled");
        }

        if (!configuration.RecurrenceFrequencies.Contains(recurrence.Frequency.ToString()))
        {
            throw new DomainValidationException("Recurrence.FrequencyNotAllowed");
        }

        if (recurrence.Count is { } count && (count < 2 || count > configuration.MaxOccurrences))
        {
            throw new DomainValidationException("Recurrence.CountInvalid");
        }
    }

    private async Task<SchedulePeriod?> PeriodAsync(int tenantId, BookingConfiguration configuration, int? schedulePeriodId, CancellationToken cancellationToken)
    {
        if (schedulePeriodId is not { } id)
        {
            return null;
        }

        if (configuration.SchedulePeriodKinds.Count == 0)
        {
            throw new DomainValidationException("SchedulePeriods.Disabled");
        }

        var all = await periods.ListAsync(tenantId, cancellationToken).ConfigureAwait(false);
        return all.FirstOrDefault(p => p.SchedulePeriodId == id && p.IsActive && configuration.SchedulePeriodKinds.Contains(p.Kind))
            ?? throw new NotFoundException();
    }

    /// <summary>A weekly series moved to another weekday follows it: the old day is replaced by the new one.</summary>
    private static int? MovedMask(RecurrencePattern pattern, DateOnly oldDate, DateOnly newDate)
    {
        if (pattern.Frequency is not (RecurrenceFrequency.Weekly or RecurrenceFrequency.Fortnightly))
        {
            return pattern.WeekdayMask;
        }

        var mask = pattern.WeekdayMask ?? RecurrencePattern.WeekdayBit(oldDate.DayOfWeek);
        var newBit = RecurrencePattern.WeekdayBit(newDate.DayOfWeek);
        return (mask & newBit) != 0 ? mask : (mask & ~RecurrencePattern.WeekdayBit(oldDate.DayOfWeek)) | newBit;
    }
}
