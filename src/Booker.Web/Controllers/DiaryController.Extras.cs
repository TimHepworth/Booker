using System.Globalization;
using Booker.Application.Booking;
using Booker.Domain.Booking;
using Booker.Domain.Exceptions;
using Booker.Domain.Tenancy;
using Booker.Web.Authorization;
using Booker.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace Booker.Web.Controllers;

/// <summary>
/// The editor's advanced parts (Phase 6): a recurring series and the dates it could not book, the attendees of a
/// session with their attendance and packages, its waiting list, and linked appointments. Each part appears only when
/// the business's configuration uses it; every change goes through the engine services.
/// </summary>
public sealed partial class DiaryController
{
    [HttpGet("/app/diary/appointments/{id:long}/extras")]
    public async Task<IActionResult> Extras(long id, [FromQuery] int? location, CancellationToken cancellationToken)
    {
        var details = await appointments.GetAsync(Tenant.TenantId, id, cancellationToken).ConfigureAwait(false);
        if (details is null)
        {
            return NotFound();
        }

        var appointment = details.Appointment;
        var engine = await bookingConfiguration.GetAsync(Tenant.TenantId, cancellationToken).ConfigureAwait(false);
        var (_, zoneId) = await diary.PlaceAsync(Tenant.TenantId, location ?? appointment.LocationId, cancellationToken).ConfigureAwait(false);
        var catalogue = await statuses.GetCatalogueAsync(cancellationToken).ConfigureAwait(false);
        var isOpen = catalogue.Find(appointment.StatusCode) is { IsTerminal: false };

        DiarySeriesDto? series = null;
        if (appointment.RecurrenceRuleId is { } ruleId
            && await recurrence.GetSeriesAsync(Tenant.TenantId, ruleId, cancellationToken).ConfigureAwait(false) is { } found)
        {
            var frequency = L["Recurrence.Frequency." + found.Rule.Pattern.Frequency].Value;
            var conflicts = new List<DiarySeriesConflictDto>();
            foreach (var conflict in found.Exceptions.Where(e => e.Kind == "Conflict"))
            {
                conflicts.Add(new DiarySeriesConflictDto(conflict.Date.ToString(DateFormat, CultureInfo.InvariantCulture),
                    conflict.Date.ToString("D", CultureInfo.CurrentCulture), await ReasonTextAsync(conflict.ReasonCode, cancellationToken).ConfigureAwait(false)));
            }

            series = new DiarySeriesDto(ruleId, L["Recurrence.Summary", frequency, found.Occurrences.Count, found.Rule.Pattern.Count].Value, conflicts);
        }

        var attendees = new List<DiaryAttendeeDto>();
        var showAttendees = appointment.Capacity > 1 || engine.AttendanceStatuses.Count > 0 || engine.SessionPackages;
        if (showAttendees)
        {
            var serviceIds = details.Services.Select(s => s.ServiceId).ToHashSet();
            foreach (var attendee in details.ActiveAttendees)
            {
                string? packageName = null;
                var options = new List<DiaryPackageOptionDto>();
                if (engine.SessionPackages || attendee.CustomerPackageId is not null)
                {
                    var owned = await packages.ListForCustomerAsync(Tenant.TenantId, attendee.CustomerId, cancellationToken).ConfigureAwait(false);
                    packageName = owned.FirstOrDefault(p => p.CustomerPackageId == attendee.CustomerPackageId) is { } used
                        ? L["Packages.Balance", used.Name, used.SessionsLeft].Value
                        : null;
                    if (engine.SessionPackages && attendee.CustomerPackageId is null && isOpen)
                    {
                        var now = clock.GetUtcNow().UtcDateTime;
                        options.AddRange(owned.Where(p => serviceIds.Contains(p.ServiceId) && p.IsUsable(now) && p.SessionsLeft >= attendee.Places)
                            .Select(p => new DiaryPackageOptionDto(p.CustomerPackageId, L["Packages.Balance", p.Name, p.SessionsLeft].Value)));
                    }
                }

                attendees.Add(new DiaryAttendeeDto(attendee.AppointmentAttendeeId, attendee.CustomerId, attendee.CustomerName, attendee.Places,
                    attendee.AttendanceStatus, packageName, options));
            }
        }

        var waiting = new List<DiaryWaitingDto>();
        if (engine.WaitingList)
        {
            foreach (var entry in await waitingLists.ListOpenAsync(Tenant.TenantId, id, cancellationToken).ConfigureAwait(false))
            {
                var detail = entry.Status == WaitingListStatus.Offered && entry.OfferExpiresUtc is { } expires
                    ? L["WaitingList.OfferUntil", BookingClock.ToLocal(expires, zoneId).ToString("g", CultureInfo.CurrentCulture)].Value
                    : entry.ServiceName;
                waiting.Add(new DiaryWaitingDto(entry.WaitingListEntryId, entry.CustomerName, entry.Places, entry.Status,
                    L["WaitingList.Status." + entry.Status].Value, detail));
            }
        }

        var links = new List<DiaryLinkDto>();
        if (engine.LinkKinds.Count > 0)
        {
            foreach (var link in await extras.ListLinksAsync(Tenant.TenantId, id, cancellationToken).ConfigureAwait(false))
            {
                var following = link.FromAppointmentId == id;
                links.Add(new DiaryLinkDto(link.AppointmentLinkId, following ? link.ToAppointmentId : link.FromAppointmentId, link.LinkKind,
                    L["Links.Kind." + link.LinkKind].Value, BookingClock.ToLocal(link.ToStartUtc, zoneId).ToString("g", CultureInfo.CurrentCulture),
                    StatusLabel(link.ToStatusCode), following));
            }
        }

        var taken = details.ActiveAttendees.Sum(a => a.Places);
        return Json(new DiaryExtrasDto(series, appointment.Capacity, taken, CanEdit && isOpen && appointment.Capacity > 1, attendees, waiting, links));
    }

    [HttpGet("/app/diary/customers/{customerId:long}/packages")]
    public async Task<IActionResult> CustomerPackages(long customerId, [FromQuery] int? service, CancellationToken cancellationToken)
    {
        if (service is not { } serviceId)
        {
            return Json(Array.Empty<DiaryPackageOptionDto>());
        }

        var usable = await packages.UsableAsync(Tenant.TenantId, customerId, serviceId, cancellationToken).ConfigureAwait(false);
        return Json(usable.Select(p => new DiaryPackageOptionDto(p.CustomerPackageId, L["Packages.Balance", p.Name, p.SessionsLeft].Value)));
    }

    [HttpPost("/app/diary/appointments/{id:long}/attendees")]
    [RequirePermission(Permissions.AppointmentsManage)]
    public Task<IActionResult> AddAttendee(long id, [FromForm] long? customerId, [FromForm] int? places, CancellationToken cancellationToken) =>
        RunAsync(id, async () =>
        {
            if (customerId is not { } customer)
            {
                throw new DomainValidationException("Booking.CustomerRequired");
            }

            await booking.AddAttendeeAsync(Tenant.TenantId, Tenant.UserId, id, new BookingAttendee(customer, null, places ?? 1), cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            return L["Diary.Saved.AttendeeAdded"].Value;
        }, cancellationToken);

    [HttpPost("/app/diary/attendees/{attendeeId:long}/remove")]
    [RequirePermission(Permissions.AppointmentsManage)]
    public Task<IActionResult> RemoveAttendee(long attendeeId, CancellationToken cancellationToken) =>
        RunAsync(attendeeId, async () =>
        {
            await booking.RemoveAttendeeAsync(Tenant.TenantId, Tenant.UserId, attendeeId, cancellationToken: cancellationToken).ConfigureAwait(false);
            return L["Diary.Saved.AttendeeRemoved"].Value;
        }, cancellationToken);

    [HttpPost("/app/diary/attendees/{attendeeId:long}/attendance")]
    [RequirePermission(Permissions.AppointmentsManage)]
    public Task<IActionResult> SetAttendance(long attendeeId, [FromForm] string? status, CancellationToken cancellationToken) =>
        RunAsync(attendeeId, async () =>
        {
            await extras.SetAttendanceAsync(Tenant.TenantId, Tenant.UserId, attendeeId, string.IsNullOrEmpty(status) ? null : status, cancellationToken)
                .ConfigureAwait(false);
            return L["Diary.Saved.Attendance"].Value;
        }, cancellationToken);

    [HttpPost("/app/diary/attendees/{attendeeId:long}/package")]
    [RequirePermission(Permissions.AppointmentsManage)]
    public Task<IActionResult> UsePackage(long attendeeId, [FromForm] long? customerPackageId, CancellationToken cancellationToken) =>
        RunAsync(attendeeId, async () =>
        {
            if (customerPackageId is not { } package)
            {
                throw new DomainValidationException("Packages.NotFound");
            }

            await packages.RedeemAsync(Tenant.TenantId, Tenant.UserId, attendeeId, package, cancellationToken: cancellationToken).ConfigureAwait(false);
            return L["Diary.Saved.PackageUsed"].Value;
        }, cancellationToken);

    [HttpPost("/app/diary/appointments/{id:long}/waiting-list")]
    [RequirePermission(Permissions.AppointmentsManage)]
    public Task<IActionResult> JoinWaitingList(long id, [FromForm] long? customerId, [FromForm] int? places, CancellationToken cancellationToken) =>
        RunAsync(id, async () =>
        {
            if (customerId is not { } customer)
            {
                throw new DomainValidationException("Booking.CustomerRequired");
            }

            await waitingLists.JoinAsync(Tenant.TenantId, Tenant.UserId, new WaitingListRequest(customer, AppointmentId: id, Places: places ?? 1),
                cancellationToken: cancellationToken).ConfigureAwait(false);
            return L["Diary.Saved.WaitingAdded"].Value;
        }, cancellationToken);

    [HttpPost("/app/diary/waiting-list/{entryId:long}/{step:regex(^(offer|accept|decline|remove)$)}")]
    [RequirePermission(Permissions.AppointmentsManage)]
    public Task<IActionResult> WaitingListAction(long entryId, string step, CancellationToken cancellationToken) =>
        RunAsync(entryId, async () =>
        {
            switch (step)
            {
                case "offer":
                    var entry = (await waitingLists.ListOpenAsync(Tenant.TenantId, cancellationToken: cancellationToken).ConfigureAwait(false))
                        .FirstOrDefault(e => e.WaitingListEntryId == entryId) ?? throw new NotFoundException();
                    var offered = await waitingLists.OfferAsync(Tenant.TenantId, entry.AppointmentId ?? entry.OfferedAppointmentId ?? 0, entryId, cancellationToken)
                        .ConfigureAwait(false);
                    return offered.Count > 0 ? L["Diary.Saved.WaitingOffered"].Value : throw new DomainValidationException("WaitingList.NothingFree");
                case "accept":
                    await waitingLists.AcceptAsync(Tenant.TenantId, Tenant.UserId, entryId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    return L["Diary.Saved.WaitingAccepted"].Value;
                default:
                    await waitingLists.CloseAsync(Tenant.TenantId, Tenant.UserId, entryId,
                        step == "decline" ? WaitingListStatus.Declined : WaitingListStatus.Removed, cancellationToken).ConfigureAwait(false);
                    return L["Diary.Saved.WaitingClosed"].Value;
            }
        }, cancellationToken);

    [HttpPost("/app/diary/series/{ruleId:long}/skip")]
    [RequirePermission(Permissions.AppointmentsManage)]
    public Task<IActionResult> SkipDate(long ruleId, [FromForm] DateOnly? date, CancellationToken cancellationToken) =>
        RunAsync(ruleId, async () =>
        {
            await recurrence.SkipDateAsync(Tenant.TenantId, Tenant.UserId, ruleId, date ?? throw new DomainValidationException("Recurrence.DateInvalid"),
                cancellationToken).ConfigureAwait(false);
            return L["Diary.Saved.DateSkipped"].Value;
        }, cancellationToken);

    [HttpPost("/app/diary/series/{ruleId:long}/book")]
    [RequirePermission(Permissions.AppointmentsManage)]
    public Task<IActionResult> BookDate(long ruleId, [FromForm] DateOnly? date, [FromForm] DateOnly? on, [FromForm] TimeOnly? time, [FromForm] int? location,
        CancellationToken cancellationToken) =>
        RunAsync(ruleId, async () =>
        {
            if (date is not { } original || time is not { } at)
            {
                throw new DomainValidationException("Recurrence.DateInvalid");
            }

            var (_, zoneId) = await diary.PlaceAsync(Tenant.TenantId, location, cancellationToken).ConfigureAwait(false);
            await recurrence.BookDateAtAsync(Tenant.TenantId, Tenant.UserId, ruleId, original, Application.Diary.DiaryService.ToUtc(on ?? original, at, zoneId),
                cancellationToken).ConfigureAwait(false);
            return L["Diary.Saved.DateBooked"].Value;
        }, cancellationToken);

    /// <summary>Runs one change and answers with a localised confirmation, or the engine's refusal in the business's words.</summary>
    private async Task<IActionResult> RunAsync(long id, Func<Task<string>> change, CancellationToken cancellationToken)
    {
        try
        {
            var message = await change().ConfigureAwait(false);
            return Json(new DiarySavedDto(id, string.Empty, message));
        }
        catch (BookerException exception) when (exception is not NotFoundException and not TenantAccessDeniedException)
        {
            return await ErrorAsync(exception, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<string> ReasonTextAsync(string? code, CancellationToken cancellationToken)
    {
        var staffTerm = await configuration.TermAsync("Term.Staff", cancellationToken: cancellationToken).ConfigureAwait(false);
        var resourceTerm = await configuration.TermAsync("Term.Resource", cancellationToken: cancellationToken).ConfigureAwait(false);
        var text = L["Error." + (code ?? "Booking.Generic"), staffTerm, resourceTerm];
        return text.ResourceNotFound ? L["Error.Booking.Generic"].Value : text.Value;
    }
}
