using System.Globalization;
using Booker.Application.Abstractions;
using Booker.Application.Booking;
using Booker.Application.Configuration;
using Booker.Application.Diary;
using Booker.Application.Entitlements;
using Booker.Application.Management;
using Booker.Domain.Booking;
using Booker.Domain.Configuration;
using Booker.Domain.Exceptions;
using Booker.Domain.Tenancy;
using Booker.Web.Authorization;
using Booker.Web.Configuration;
using Booker.Web.Infrastructure;
using Booker.Web.Localization;
using Booker.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

namespace Booker.Web.Controllers;

/// <summary>
/// The appointment diary (spec §14). One page and one JavaScript module serve every business; the configuration
/// decides the columns, the slot size, the words and the editor's fields. Every change goes through the booking
/// engine, which re-checks it: a refused drag comes back as a localised reason and the diary puts the appointment back.
/// Reading needs Appointments.View; every change needs Appointments.Manage.
/// </summary>
[RequirePermission(Permissions.AppointmentsView)]
public sealed partial class DiaryController(
    ITenantContext tenant,
    CurrentConfiguration baseConfiguration,
    CurrentConfiguration configuration,
    ICustomFieldRepository customFields,
    IStringLocalizer<SharedResource> localizer,
    DiaryService diary,
    AppointmentBookingService booking,
    IAppointmentRepository appointments,
    IAppointmentStatusRepository statuses,
    IBookingConfigurationProvider bookingConfiguration,
    ILocationRepository locations,
    IServiceRepository services,
    ICustomerRepository customers,
    RecurrenceService recurrence,
    AppointmentExtrasService extras,
    PackageService packages,
    WaitingListService waitingLists,
    ISchedulePeriodRepository periods,
    ISubscriptionEntitlementService entitlements,
    TimeProvider clock) : ManagementControllerBase(tenant, baseConfiguration, customFields, localizer)
{
    private const string LocalFormat = "yyyy-MM-dd'T'HH:mm";
    private const string DateFormat = "yyyy-MM-dd";

    private bool CanEdit => Tenant.HasPermission(Permissions.AppointmentsManage);

    [HttpGet("/app/diary")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var resolved = await configuration.GetAsync(cancellationToken).ConfigureAwait(false);
        var engine = await bookingConfiguration.GetAsync(Tenant.TenantId, cancellationToken).ConfigureAwait(false);
        var settings = resolved?.Diary ?? new Application.Templates.DiarySettings(DiaryView.Day, DiaryView.Agenda, DiaryColumnType.Staff, 30, 15, "08:00", "20:00");
        // Month and agenda views are a plan feature (spec §22); every plan has day and week.
        string[] views = await entitlements.IsEnabledAsync(Tenant.TenantId, FeatureKeys.AllDiaryViews, cancellationToken).ConfigureAwait(false)
            ? ["Day", "Week", "Month", "Agenda"]
            : ["Day", "Week"];
        string Allowed(DiaryView view) => views.Contains(view.ToString()) ? view.ToString() : views[0];
        var usesStaff = engine.StaffMode != AllocationMode.None;
        var usesResources = engine.ResourceMode != AllocationMode.None;

        var columnTypes = new List<string>();
        void AddColumn(string type)
        {
            if (!columnTypes.Contains(type))
            {
                columnTypes.Add(type);
            }
        }

        AddColumn(settings.ColumnType.ToString());
        if (usesStaff)
        {
            AddColumn(nameof(DiaryColumnType.Staff));
        }

        if (usesResources)
        {
            AddColumn(nameof(DiaryColumnType.Resource));
        }

        var activeLocations = (await locations.ListAsync(Tenant.TenantId, cancellationToken: cancellationToken).ConfigureAwait(false))
            .Where(l => l.IsActive).OrderBy(l => l.SortOrder).ThenBy(l => l.LocationId).ToList();
        var serviceList = (await services.ListAsync(Tenant.TenantId, cancellationToken: cancellationToken).ConfigureAwait(false))
            .Where(s => s.IsActive).OrderBy(s => s.SortOrder).ThenBy(s => s.Name, StringComparer.CurrentCulture).ToList();
        var catalogue = await statuses.GetCatalogueAsync(cancellationToken).ConfigureAwait(false);
        var (_, zoneId) = await diary.PlaceAsync(Tenant.TenantId, null, cancellationToken).ConfigureAwait(false);
        var today = DateOnly.FromDateTime(BookingClock.ToLocal(clock.GetUtcNow().UtcDateTime, zoneId));

        var buffers = resolved?.Capability("Buffers");
        var terms = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, term) in new[] { ("staff", "Term.Staff"), ("resource", "Term.Resource"), ("customer", "Term.Customer"), ("service", "Term.Service"), ("appointment", "Term.Appointment"), ("location", "Term.Location") })
        {
            var resolvedTerm = await configuration.ResolveTermAsync(term, cancellationToken).ConfigureAwait(false);
            terms[key] = resolvedTerm.Forms.Singular;
            terms[key + "Plural"] = resolvedTerm.Forms.Plural;
        }

        var config = new DiaryClientConfig
        {
            DefaultView = Allowed(settings.DefaultView),
            MobileView = Allowed(settings.MobileDefaultView),
            Views = views,
            ColumnType = columnTypes[0],
            ColumnTypes = columnTypes,
            SlotMinutes = settings.SlotIntervalMinutes,
            DefaultDurationMinutes = settings.DefaultDurationMinutes,
            DayStartMinute = Minutes(settings.DayStartLocal, 8 * 60),
            DayEndMinute = Minutes(settings.DayEndLocal, 20 * 60),
            Culture = CultureInfo.CurrentUICulture.Name,
            FirstDayOfWeek = (int)CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek,
            Today = today.ToString(DateFormat, CultureInfo.InvariantCulture),
            CanEdit = CanEdit,
            UsesStaff = usesStaff,
            UsesResources = usesResources,
            VariableDuration = engine.VariableDuration,
            DurationStepMinutes = engine.VariableDuration ? engine.DurationStepMinutes : settings.SlotIntervalMinutes,
            ShowBuffers = buffers is not null && (buffers.Parameter<bool?>("showInDiary") ?? true),
            Locations = [.. activeLocations.Select(l => new DiaryOption(l.LocationId, l.Name))],
            Services = [.. serviceList.Select(s => new DiaryServiceOption(s.ServiceId, s.Name, s.ColourKey, s.DurationMinutes))],
            Statuses = [.. catalogue.Statuses.OrderBy(s => s.SortOrder).Select(s => new DiaryStatusOption(s.Code, StatusLabel(s.Code), s.IsTerminal, s.IsCancellation))],
            Transitions = catalogue.Statuses.ToDictionary(s => s.Code, s => (IReadOnlyList<string>)[.. catalogue.NextStatuses(s.Code)], StringComparer.Ordinal),
            Terms = terms,
            MaxServices = Math.Max(1, engine.MaxServicesPerBooking),
            RepeatFrequencies = [.. CapabilityCatalog.RecurrenceFrequencies.Where(f => engine.Recurrence && engine.RecurrenceFrequencies.Contains(f))
                .Select(f => new DiaryStatusOption(f, L["Recurrence.Frequency." + f].Value, false, false))],
            MaxOccurrences = engine.MaxOccurrences,
            SchedulePeriods = engine.SchedulePeriodKinds.Count == 0 ? []
                : [.. (await periods.ListAsync(Tenant.TenantId, cancellationToken).ConfigureAwait(false))
                    .Where(p => p.IsActive && p.EndLocalDate >= today && engine.SchedulePeriodKinds.Contains(p.Kind))
                    .Select(p => new DiaryOption(p.SchedulePeriodId, p.Name))],
            GroupSessions = engine.GroupSessions,
            WaitingList = engine.WaitingList,
            Packages = engine.SessionPackages,
            AttendanceStatuses = [.. engine.AttendanceStatuses.Select(a => new DiaryStatusOption(a, L["Attendance." + a].Value, false, false))],
            LinkKinds = [.. engine.LinkKinds.Select(k => new DiaryStatusOption(k, L["Links.Kind." + k].Value, false, false))],
            FollowUpDays = engine.DefaultFollowUpDays,
        };

        ViewData["Title"] = terms["appointmentPlural"];
        return View(new DiaryPageModel
        {
            Config = config,
            AppointmentFields = new CustomFieldsModel
            {
                Definitions = await FieldDefinitionsAsync(FieldEntity.Appointment, cancellationToken).ConfigureAwait(false),
                IdPrefix = "diary_field_",
                NamePrefix = "Fields",
            },
        });
    }

    [HttpGet("/app/diary/feed")]
    public async Task<IActionResult> Feed([FromQuery] DateOnly? start, [FromQuery] int days = 1, [FromQuery] int? location = null, CancellationToken cancellationToken = default)
    {
        if (start is not { } startDate)
        {
            return Refused("Booking.RangeInvalid", StatusCodes.Status400BadRequest);
        }

        // More than a week at once is the month view, which the plan may not include.
        if (days > 7 && !await entitlements.IsEnabledAsync(Tenant.TenantId, FeatureKeys.AllDiaryViews, cancellationToken).ConfigureAwait(false))
        {
            return Refused("Subscription.FeatureNotIncluded", StatusCodes.Status403Forbidden);
        }

        try
        {
            var feed = await diary.GetFeedAsync(new DiaryQuery(Tenant.TenantId, startDate, days, location), cancellationToken).ConfigureAwait(false);
            var now = BookingClock.ToLocal(clock.GetUtcNow().UtcDateTime, feed.TimeZoneId);
            return Json(new DiaryFeedDto(
                feed.StartDate.ToString(DateFormat, CultureInfo.InvariantCulture), feed.Days, feed.TimeZoneId, feed.LocationId, Local(now),
                [.. feed.Staff.Select(c => new DiaryColumnDto(c.Id, c.Name, c.ColourKey))],
                [.. feed.Resources.Select(c => new DiaryColumnDto(c.Id, c.Name, c.ColourKey))],
                [.. feed.Appointments.Select(a => new DiaryAppointmentDto(
                    a.AppointmentId, a.BookingReference, Local(a.Start), Local(a.End), a.StatusCode, StatusLabel(a.StatusCode), a.Title, a.CustomerName,
                    a.PlacesTaken, a.Capacity, a.ServiceId, a.ServiceName, a.ServiceCount, a.ColourKey,
                    a.PriceAmount is { } price ? Money.Format(price, a.CurrencyCode) : null, RowVersionText(a.RowVersion),
                    [.. a.Staff.Select(Allocation)], [.. a.Resources.Select(Allocation)], a.Repeats))],
                [.. feed.Unavailable.Select(s => new DiaryShadeDto(s.OwnerKind.ToString(), s.OwnerId, s.Date.ToString(DateFormat, CultureInfo.InvariantCulture), s.StartMinute, s.EndMinute))]));
        }
        catch (BookerException exception) when (exception is DomainValidationException)
        {
            return await ErrorAsync(exception, cancellationToken).ConfigureAwait(false);
        }
    }

    [HttpGet("/app/diary/appointments/{id:long}")]
    public async Task<IActionResult> Details(long id, [FromQuery] int? location, CancellationToken cancellationToken)
    {
        var details = await appointments.GetAsync(Tenant.TenantId, id, cancellationToken).ConfigureAwait(false);
        if (details is null)
        {
            return NotFound();
        }

        var appointment = details.Appointment;
        var (_, zoneId) = await diary.PlaceAsync(Tenant.TenantId, location ?? appointment.LocationId, cancellationToken).ConfigureAwait(false);
        var start = BookingClock.ToLocal(appointment.StartUtc, zoneId);
        var catalogue = await statuses.GetCatalogueAsync(cancellationToken).ConfigureAwait(false);
        var primary = details.ActiveAttendees.FirstOrDefault(a => a.IsPrimary) ?? details.ActiveAttendees.FirstOrDefault();
        var fieldValues = await FieldValuesAsync(FieldEntity.Appointment, id, cancellationToken).ConfigureAwait(false);

        return Json(new DiaryAppointmentDetailsDto(
            appointment.AppointmentId, appointment.BookingReference, RowVersionText(appointment.RowVersion),
            start.ToString(DateFormat, CultureInfo.InvariantCulture), start.ToString("HH:mm", CultureInfo.InvariantCulture),
            (int)Math.Round((appointment.EndUtc - appointment.StartUtc).TotalMinutes),
            details.Services.Count > 0 ? details.Services[0].ServiceId : null, details.Services.Count,
            details.Staff.FirstOrDefault(s => s.IsActive)?.OwnerId ?? (details.Staff.Count > 0 ? details.Staff[0].OwnerId : null),
            details.Resources.FirstOrDefault(r => r.IsActive)?.OwnerId ?? (details.Resources.Count > 0 ? details.Resources[0].OwnerId : null),
            appointment.LocationId, primary?.CustomerId, primary?.CustomerName, details.ActiveAttendees.Count(), appointment.StatusCode,
            StatusLabel(appointment.StatusCode), [.. catalogue.NextStatuses(appointment.StatusCode).Where(s => s != AppointmentStatusCatalogue.Reserved)],
            appointment.InternalNotes,
            appointment.PriceAmount is { } price ? Money.Format(price, appointment.CurrencyCode) : null,
            appointment.DepositAmount > 0 ? Money.Format(appointment.DepositAmount, appointment.CurrencyCode) : null,
            fieldValues, [.. details.Services.Select(s => s.ServiceId)], appointment.RecurrenceRuleId is not null, appointment.Capacity));
    }

    [HttpGet("/app/diary/customers")]
    public async Task<IActionResult> Customers([FromQuery] string? q, CancellationToken cancellationToken)
    {
        if (!Tenant.HasPermission(Permissions.CustomersView) && !CanEdit)
        {
            return Forbid();
        }

        var page = await customers.SearchAsync(Tenant.TenantId, string.IsNullOrWhiteSpace(q) ? null : q.Trim(), false, 1, 10, cancellationToken).ConfigureAwait(false);
        return Json(page.Items.Select(c => new DiaryCustomerDto(c.CustomerId, c.DisplayName, c.Email ?? c.Phone)));
    }

    [HttpPost("/app/diary/appointments")]
    [RequirePermission(Permissions.AppointmentsManage)]
    public async Task<IActionResult> Create(DiaryAppointmentForm form, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(form);
        try
        {
            var request = await RequestAsync(form, existing: null, cancellationToken).ConfigureAwait(false);
            if (request is null)
            {
                return InvalidForm();
            }

            if (!string.IsNullOrEmpty(form.RepeatFrequency))
            {
                if (!Enum.TryParse<RecurrenceFrequency>(form.RepeatFrequency, out var frequency) || !Enum.IsDefined(frequency))
                {
                    return Refused("Recurrence.FrequencyNotAllowed", StatusCodes.Status422UnprocessableEntity);
                }

                var weekly = frequency is RecurrenceFrequency.Weekly or RecurrenceFrequency.Fortnightly;
                var mask = weekly && form.RepeatWeekdays.Count > 0 ? form.RepeatWeekdays.Aggregate(0, (all, bit) => all | bit) : (int?)null;
                var series = await recurrence.CreateSeriesAsync(request,
                    new RecurrenceRequest(frequency, form.RepeatInterval ?? 1, mask, null, form.RepeatUntil, form.RepeatCount, form.RepeatPeriodId),
                    cancellationToken).ConfigureAwait(false);
                var first = series.Created[0].AppointmentId;
                if (form.CustomerPackageId is { } seriesPackage)
                {
                    await RedeemPrimaryAsync(first, seriesPackage, cancellationToken).ConfigureAwait(false);
                }

                var seriesMessage = L["Diary.Saved.Series", series.Created.Count].Value;
                if (series.Conflicts.Count > 0)
                {
                    seriesMessage += " " + L["Diary.Saved.SeriesConflicts", series.Conflicts.Count].Value;
                }

                return Json(new DiarySavedDto(first, string.Empty, seriesMessage));
            }

            var result = await InTransactionAsync(async () =>
            {
                var created = form.LinkFromId is { } linkFrom && !string.IsNullOrEmpty(form.LinkKind)
                    ? await extras.BookLinkedAsync(linkFrom, form.LinkKind, request, cancellationToken).ConfigureAwait(false)
                    : await booking.CreateAsync(request, cancellationToken).ConfigureAwait(false);
                if (form.CustomerPackageId is { } package)
                {
                    await RedeemPrimaryAsync(created.AppointmentId, package, cancellationToken).ConfigureAwait(false);
                }

                return created;
            }, cancellationToken).ConfigureAwait(false);
            return Json(new DiarySavedDto(result.AppointmentId, RowVersionText(result.RowVersion), L["Diary.Saved.Created", result.BookingReference].Value));
        }
        catch (BookerException exception) when (exception is not NotFoundException and not TenantAccessDeniedException)
        {
            return await ErrorAsync(exception, cancellationToken).ConfigureAwait(false);
        }
    }

    [HttpPost("/app/diary/appointments/{id:long}")]
    [RequirePermission(Permissions.AppointmentsManage)]
    public async Task<IActionResult> Update(long id, DiaryAppointmentForm form, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(form);
        try
        {
            var existing = await appointments.GetAsync(Tenant.TenantId, id, cancellationToken).ConfigureAwait(false);
            if (existing is null)
            {
                return NotFound();
            }

            if (ParseRowVersion(form.RowVersion) is not { } rowVersion)
            {
                return Refused("ConcurrencyConflict", StatusCodes.Status409Conflict);
            }

            var request = await RequestAsync(form, existing, cancellationToken).ConfigureAwait(false);
            if (request is null)
            {
                return InvalidForm();
            }

            rowVersion = await booking.UpdateAsync(id, rowVersion, request, cancellationToken).ConfigureAwait(false);
            var message = L["Diary.Saved.Updated"].Value;
            if (form.Scope == "following" && existing.Appointment.RecurrenceRuleId is not null)
            {
                // The edits above become the pattern for this occurrence and every later one (a new series from here).
                var series = await recurrence.ChangeThisAndFollowingAsync(Tenant.TenantId, Tenant.UserId, id, rowVersion, request.StartUtc,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                rowVersion = (await appointments.GetAsync(Tenant.TenantId, id, cancellationToken).ConfigureAwait(false))!.Appointment.RowVersion;
                message = L["Diary.Saved.SeriesUpdated", series.Created.Count + 1].Value;
                if (series.Conflicts.Count > 0)
                {
                    message += " " + L["Diary.Saved.SeriesConflicts", series.Conflicts.Count].Value;
                }
            }

            if (!string.IsNullOrEmpty(form.Status) && form.Status != existing.Appointment.StatusCode)
            {
                rowVersion = await booking.ChangeStatusAsync(Tenant.TenantId, Tenant.UserId, id, rowVersion, form.Status, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }

            return Json(new DiarySavedDto(id, RowVersionText(rowVersion), message));
        }
        catch (BookerException exception) when (exception is not NotFoundException and not TenantAccessDeniedException)
        {
            return await ErrorAsync(exception, cancellationToken).ConfigureAwait(false);
        }
    }

    [HttpPost("/app/diary/appointments/{id:long}/move")]
    [RequirePermission(Permissions.AppointmentsManage)]
    public async Task<IActionResult> Move(long id, DiaryMoveForm form, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(form);
        if (form.Date is not { } date || form.Time is not { } time)
        {
            return Refused("Booking.RangeInvalid", StatusCodes.Status422UnprocessableEntity);
        }

        if (ParseRowVersion(form.RowVersion) is not { } rowVersion)
        {
            return Refused("ConcurrencyConflict", StatusCodes.Status409Conflict);
        }

        DiaryOwnerKind? kind = form.ColumnKind switch
        {
            nameof(DiaryOwnerKind.Staff) => DiaryOwnerKind.Staff,
            nameof(DiaryOwnerKind.Resource) => DiaryOwnerKind.Resource,
            _ => null,
        };

        try
        {
            var moved = await diary.MoveAsync(new DiaryMove(Tenant.TenantId, Tenant.UserId, id, rowVersion, date, time, form.Duration, kind,
                form.FromColumn, form.ToColumn, form.LocationId, form.IgnoreWorkingHours), cancellationToken).ConfigureAwait(false);
            return Json(new DiarySavedDto(id, RowVersionText(moved), L["Diary.Saved.Moved"].Value));
        }
        catch (BookerException exception) when (exception is not NotFoundException and not TenantAccessDeniedException)
        {
            return await ErrorAsync(exception, cancellationToken).ConfigureAwait(false);
        }
    }

    [HttpPost("/app/diary/appointments/{id:long}/status")]
    [RequirePermission(Permissions.AppointmentsManage)]
    public async Task<IActionResult> Status(
        long id, [FromForm] string? status, [FromForm] string? rowVersion, [FromForm] string? reason, [FromForm] string? scope, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(status))
        {
            return Refused("Booking.StatusInvalid", StatusCodes.Status422UnprocessableEntity);
        }

        if (ParseRowVersion(rowVersion) is not { } expected)
        {
            return Refused("ConcurrencyConflict", StatusCodes.Status409Conflict);
        }

        try
        {
            if (status == AppointmentStatusCatalogue.Cancelled && scope == "following")
            {
                await recurrence.CancelThisAndFollowingAsync(Tenant.TenantId, Tenant.UserId, id, reason, cancellationToken).ConfigureAwait(false);
                return Json(new DiarySavedDto(id, string.Empty, L["Diary.Saved.SeriesCancelled"].Value));
            }

            var changed = status == AppointmentStatusCatalogue.Cancelled
                ? await booking.CancelAsync(Tenant.TenantId, Tenant.UserId, id, expected, reason, cancellationToken: cancellationToken).ConfigureAwait(false)
                : await booking.ChangeStatusAsync(Tenant.TenantId, Tenant.UserId, id, expected, status, reason: reason, cancellationToken: cancellationToken).ConfigureAwait(false);
            return Json(new DiarySavedDto(id, RowVersionText(changed), L["Diary.Saved.Status", StatusLabel(status)].Value));
        }
        catch (BookerException exception) when (exception is not NotFoundException and not TenantAccessDeniedException)
        {
            return await ErrorAsync(exception, cancellationToken).ConfigureAwait(false);
        }
    }

    // ---------------------------------------------------------------- Helpers

    /// <summary>Builds the engine request from the editor. Returns null (with model errors) when the form is incomplete.</summary>
    private async Task<BookingRequest?> RequestAsync(DiaryAppointmentForm form, AppointmentDetails? existing, CancellationToken cancellationToken)
    {
        if (form.ServiceId is not { } serviceId)
        {
            AddError("Booking.ServiceRequired");
        }

        if (form.CustomerId is null)
        {
            AddError("Booking.CustomerRequired");
        }

        if (form.Date is null || form.Time is null)
        {
            AddError("Booking.RangeInvalid");
        }

        var definitions = await FieldDefinitionsAsync(FieldEntity.Appointment, cancellationToken).ConfigureAwait(false);
        var fields = ReadFields(definitions, form.Fields);
        if (!ModelState.IsValid)
        {
            return null;
        }

        var engine = await bookingConfiguration.GetAsync(Tenant.TenantId, cancellationToken).ConfigureAwait(false);
        var (location, zoneId) = await diary.PlaceAsync(Tenant.TenantId, form.LocationId, cancellationToken).ConfigureAwait(false);
        var startUtc = DiaryService.ToUtc(form.Date!.Value, form.Time!.Value, zoneId);

        // The first service, then the further services the editor shows when the business combines services (each keeps
        // its length when it was already on the appointment in that place). Otherwise further services stay as they are.
        var lines = new List<BookingServiceLine> { new(form.ServiceId!.Value, engine.VariableDuration ? form.Duration : null) };
        if (engine.MaxServicesPerBooking > 1)
        {
            var extra = form.ExtraServiceIds.Where(v => v is not null).Select(v => v!.Value).ToList();
            for (var i = 0; i < extra.Count; i++)
            {
                var kept = existing is not null && existing.Services.Count > i + 1 && existing.Services[i + 1].ServiceId == extra[i]
                    ? existing.Services[i + 1].DurationMinutes
                    : (int?)null;
                lines.Add(new BookingServiceLine(extra[i], kept));
            }
        }
        else if (existing is not null)
        {
            lines.AddRange(existing.Services.Skip(1).Select(s => new BookingServiceLine(s.ServiceId, s.DurationMinutes)));
        }

        // The editor changes the main customer; other attendees of a group appointment keep their places.
        var attendees = new List<BookingAttendee> { new(form.CustomerId!.Value) };
        if (existing is not null)
        {
            var primary = existing.ActiveAttendees.FirstOrDefault(a => a.IsPrimary) ?? existing.ActiveAttendees.FirstOrDefault();
            attendees.Clear();
            attendees.Add(new BookingAttendee(form.CustomerId.Value, primary?.ServiceRecipientId, primary?.Places ?? 1));
            attendees.AddRange(existing.ActiveAttendees.Where(a => a != primary && a.CustomerId != form.CustomerId)
                .Select(a => new BookingAttendee(a.CustomerId, a.ServiceRecipientId, a.Places)));
        }

        return new BookingRequest
        {
            TenantId = Tenant.TenantId,
            ActorUserId = Tenant.UserId,
            Source = BookingSource.Staff,
            StartUtc = startUtc,
            Services = lines,
            Attendees = attendees,
            StaffIds = form.StaffId is { } staffId && engine.StaffMode != AllocationMode.None ? [staffId] : [],
            ResourceIds = form.ResourceId is { } resourceId && engine.ResourceMode != AllocationMode.None ? [resourceId] : [],
            LocationId = location?.LocationId,
            Capacity = existing?.Appointment.Capacity,
            Title = existing?.Appointment.Title,
            InternalNotes = string.IsNullOrWhiteSpace(form.Notes) ? null : form.Notes.Trim(),
            FieldValues = fields,
            IgnoreWorkingHours = form.IgnoreWorkingHours,
        };
    }

    /// <summary>Pays for the main customer's place on a just-booked appointment with one of their packages.</summary>
    private async Task RedeemPrimaryAsync(long appointmentId, long customerPackageId, CancellationToken cancellationToken)
    {
        var created = await appointments.GetAsync(Tenant.TenantId, appointmentId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException();
        var primary = created.ActiveAttendees.FirstOrDefault(a => a.IsPrimary) ?? created.ActiveAttendees.First();
        await packages.RedeemAsync(Tenant.TenantId, Tenant.UserId, primary.AppointmentAttendeeId, customerPackageId, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
    }

    private UnprocessableEntityObjectResult InvalidForm()
    {
        var message = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).FirstOrDefault(m => !string.IsNullOrEmpty(m))
                      ?? L["Error.Booking.Generic"].Value;
        return UnprocessableEntity(new DiaryErrorDto("Invalid", message));
    }

    private JsonResult Refused(string code, int status)
    {
        var result = Json(new DiaryErrorDto(code, L["Error." + code].Value));
        result.StatusCode = status;
        return result;
    }

    /// <summary>A refusal from the engine or the database as a localised message in the business's own words.</summary>
    private async Task<IActionResult> ErrorAsync(BookerException exception, CancellationToken cancellationToken)
    {
        var staffTerm = await configuration.TermAsync("Term.Staff", cancellationToken: cancellationToken).ConfigureAwait(false);
        var resourceTerm = await configuration.TermAsync("Term.Resource", cancellationToken: cancellationToken).ConfigureAwait(false);
        var code = exception switch
        {
            BookingConflictException conflict => conflict.OwnerKind == "Resource" ? "Booking.Conflict.Resource" : "Booking.Conflict.Staff",
            _ => exception.ReasonCode,
        };
        var text = L["Error." + code, staffTerm, resourceTerm];
        var message = text.ResourceNotFound ? L["Error.Booking.Generic"].Value : text.Value;
        var status = exception is ConcurrencyConflictException or BookingConflictException or CapacityExceededException
            or InvalidStatusTransitionException or ReservationExpiredException
            ? StatusCodes.Status409Conflict
            : StatusCodes.Status422UnprocessableEntity;
        var result = Json(new DiaryErrorDto(code, message));
        result.StatusCode = status;
        return result;
    }

    private string StatusLabel(string code)
    {
        var text = L["AppointmentStatus." + code];
        return text.ResourceNotFound ? code : text.Value;
    }

    private static DiaryAllocationDto Allocation(DiaryAllocation a) =>
        new(a.OwnerId, Local(a.Start), Local(a.End), Local(a.BlockStart), Local(a.BlockEnd));

    private static string Local(DateTime value) => value.ToString(LocalFormat, CultureInfo.InvariantCulture);

    private static int Minutes(string hhmm, int fallback) =>
        TimeOnly.TryParseExact(hhmm, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? (time.Hour * 60) + time.Minute
        : hhmm == "24:00" ? 1440 : fallback;
}
