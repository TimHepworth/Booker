using System.Globalization;
using Booker.Application.Booking;
using Booker.Application.Configuration;
using Booker.Application.Payments;
using Booker.Application.PublicBooking;
using Booker.Domain.Booking;
using Booker.Domain.Configuration;
using Booker.Domain.Exceptions;
using Booker.Domain.Management;
using Booker.Web.Infrastructure;
using Booker.Web.Localization;
using Booker.Web.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Localization;

namespace Booker.Web.Controllers;

/// <summary>
/// The public booking page of a business (spec §18): <c>/book/{slug}</c>. The steps and what each offers come from the
/// business's template and data; the page carries the customer's choices from step to step and the server checks
/// them all again, recalculating times and prices when the customer confirms. Generic: no industry knowledge.
/// </summary>
[Route("book/{slug}")]
[EnableRateLimiting(RateLimitPolicies.PublicBookingRead)]
public sealed class PublicBookingController(
    PublicBookingService booking,
    CustomerPaymentService payments,
    TerminologyService terminology,
    IDataProtectionProvider protection,
    IConfiguration settings,
    TimeProvider clock,
    IStringLocalizer<SharedResource> localizer) : Controller
{
    private const string AnyChoice = "any";
    private readonly IDataProtector _manage = protection.CreateProtector("Booker.PublicBooking.Manage.v1");
    private readonly IDataProtector _issued = protection.CreateProtector("Booker.PublicBooking.Issued.v1");
    private readonly IDataProtector _payment = protection.CreateProtector("Booker.PublicBooking.Payment.v1");

    private static string Culture => CultureInfo.CurrentUICulture.Name;

    private int MinimumSecondsToSubmit => settings.GetValue("Booker:PublicBooking:MinimumSecondsToSubmit", 3);

    [HttpGet("")]
    public async Task<IActionResult> Index(string slug, [FromQuery] PublicChoiceForm choice, [FromQuery] string? date, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(choice);
        choice.RecipientAnswered = Request.Query.ContainsKey("recipient");
        var catalogue = await CatalogueAsync(slug, cancellationToken).ConfigureAwait(false);
        var browse = DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : (DateOnly?)null;
        var page = await BuildAsync(catalogue, choice, browse, ViewData["PublicError"] as string, cancellationToken).ConfigureAwait(false);
        if (page.Step == PublicStep.Details)
        {
            page.Details = new PublicDetailsForm { Issued = Issue() };
        }

        return View(page);
    }

    /// <summary>The customer's details: checked here, then the booking is priced and shown for review.</summary>
    [HttpPost("review")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(RateLimitPolicies.PublicBookingWrite)]
    public async Task<IActionResult> Review(
        string slug, [FromForm(Name = "Choice")] PublicChoiceForm choice, [FromForm(Name = "Details")] PublicDetailsForm details, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(details);
        var catalogue = await CatalogueAsync(slug, cancellationToken).ConfigureAwait(false);
        if (IsSpam(details, checkTime: true))
        {
            return Refused(catalogue, choice);
        }

        var page = await BuildAsync(catalogue, choice, null, null, cancellationToken).ConfigureAwait(false);
        if (page.Step != PublicStep.Details)
        {
            return Redirect(page.Url(choice));
        }

        ValidateDetails(catalogue, page, details, out _);
        page.Details = details;
        if (!ModelState.IsValid)
        {
            Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
            return View("Index", page);
        }

        try
        {
            await QuoteForReviewAsync(page, catalogue, choice, cancellationToken).ConfigureAwait(false);
        }
        catch (DomainValidationException exception)
        {
            return await TimeTakenAsync(catalogue, choice, exception, cancellationToken).ConfigureAwait(false);
        }

        return View("Index", Reviewing(page, details));
    }

    /// <summary>Books it. Everything is checked again by the engine; the time may have gone since the review.</summary>
    [HttpPost("confirm")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(RateLimitPolicies.PublicBookingWrite)]
    public async Task<IActionResult> Confirm(
        string slug, [FromForm(Name = "Choice")] PublicChoiceForm choice, [FromForm(Name = "Details")] PublicDetailsForm details, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(details);
        var catalogue = await CatalogueAsync(slug, cancellationToken).ConfigureAwait(false);
        if (IsSpam(details, checkTime: false))
        {
            return Refused(catalogue, choice);
        }

        var page = await BuildAsync(catalogue, choice, null, null, cancellationToken).ConfigureAwait(false);
        if (page.Step != PublicStep.Details)
        {
            return Redirect(page.Url(choice));
        }

        ValidateDetails(catalogue, page, details, out var parsed);
        page.Details = details;
        if (!details.Agree)
        {
            ModelState.AddModelError("Details.Agree", localizer["Error.PublicBooking.AgreeRequired"]);
        }

        if (!ModelState.IsValid || parsed is null)
        {
            Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
            if (ModelState.ContainsKey("Details.Agree") && ModelState.ErrorCount == 1)
            {
                await QuoteForReviewAsync(page, catalogue, choice, cancellationToken).ConfigureAwait(false);
                return View("Index", Reviewing(page, details));
            }

            return View("Index", page);
        }

        PublicConfirmation confirmation;
        try
        {
            var tenantId = catalogue.Business.TenantId;
            confirmation = await booking.BookAsync(catalogue, choice.ToChoice(), parsed, checkoutId =>
            {
                var payment = $"/book/{catalogue.Business.Slug}/payment/{PaymentToken(tenantId, checkoutId)}";
                return (AbsoluteUrl(payment), AbsoluteUrl(payment + "?cancelled=true"));
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (DomainValidationException exception) when (exception.ReasonCode is "PublicBooking.PaymentUnavailable" or "Booking.AddressRequired"
                                                              or "Booking.OutsideServiceArea" or "Booking.FieldRequired" or "Booking.FieldInvalid"
                                                              or "Booking.TooManyAttendees" or "Booking.RecipientRequired")
        {
            page.Error = Message(catalogue, exception);
            Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
            return View("Index", page);
        }
        catch (BookerException exception) when (exception is DomainValidationException or BookingConflictException or CapacityExceededException)
        {
            return await TimeTakenAsync(catalogue, choice, exception, cancellationToken).ConfigureAwait(false);
        }

        if (confirmation.PaymentUrl is { } paymentUrl)
        {
            // Held until Stripe tells us the payment went through; Stripe's page takes the card (spec §24).
            return Redirect(paymentUrl.ToString());
        }

        var token = ManageToken(catalogue.Business.TenantId, confirmation.AppointmentId, confirmation.CustomerId);
        return Redirect($"/book/{catalogue.Business.Slug}/booking/{token}?booked=true");
    }

    /// <summary>
    /// Where Stripe sends the customer back. The payment is never taken as done from this visit: the page waits for
    /// the verified webhook to confirm the booking, then moves on to the booking's own page. Coming back without
    /// paying lets the time go at once.
    /// </summary>
    [HttpGet("payment/{token}")]
    public async Task<IActionResult> Payment(string slug, string token, [FromQuery] bool cancelled, CancellationToken cancellationToken)
    {
        var (business, checkoutId) = await ReadPaymentTokenAsync(slug, token, cancellationToken).ConfigureAwait(false);
        if (cancelled)
        {
            await payments.CancelCheckoutAsync(business.TenantId, checkoutId, cancellationToken).ConfigureAwait(false);
        }

        var checkout = await payments.GetCheckoutAsync(business.TenantId, checkoutId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException();
        var state = PaymentState(checkout);
        if (state == PublicPaymentState.Confirmed)
        {
            return Redirect($"/book/{business.Slug}/booking/{ManageToken(business.TenantId, checkout.AppointmentId, checkout.CustomerId)}?booked=true");
        }

        return View("Payment", new PublicPaymentPage
        {
            Business = business,
            State = state,
            Amount = checkout.Amount,
            CurrencyCode = checkout.CurrencyCode,
            StatusUrl = $"/book/{business.Slug}/payment/{token}/status",
            BookAgainUrl = $"/book/{business.Slug}",
        });
    }

    /// <summary>Polled by the waiting page: the payment's state as the server knows it.</summary>
    [HttpGet("payment/{token}/status")]
    public async Task<IActionResult> PaymentStatus(string slug, string token, CancellationToken cancellationToken)
    {
        var (business, checkoutId) = await ReadPaymentTokenAsync(slug, token, cancellationToken).ConfigureAwait(false);
        var checkout = await payments.GetCheckoutAsync(business.TenantId, checkoutId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException();
        Response.Headers.CacheControl = "no-store";
        return Json(new { state = PaymentState(checkout).ToString() });
    }

    [HttpGet("booking/{token}")]
    public async Task<IActionResult> Manage(string slug, string token, [FromQuery] bool booked, [FromQuery] bool cancelled, CancellationToken cancellationToken)
    {
        var (business, appointmentId, customerId) = await ReadTokenAsync(slug, token, cancellationToken).ConfigureAwait(false);
        var view = await booking.GetBookingAsync(business, appointmentId, customerId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException();
        return View("Manage", await ResultPageAsync(business, view, token, booked, cancelled, cancellationToken).ConfigureAwait(false));
    }

    [HttpPost("booking/{token}/cancel")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(RateLimitPolicies.PublicBookingWrite)]
    public async Task<IActionResult> Cancel(string slug, string token, CancellationToken cancellationToken)
    {
        var (business, appointmentId, customerId) = await ReadTokenAsync(slug, token, cancellationToken).ConfigureAwait(false);
        try
        {
            await booking.CancelAsync(business, appointmentId, customerId, cancellationToken).ConfigureAwait(false);
        }
        catch (BookerException exception) when (exception is DomainValidationException or InvalidStatusTransitionException)
        {
            var view = await booking.GetBookingAsync(business, appointmentId, customerId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException();
            var page = await ResultPageAsync(business, view, token, false, false, cancellationToken).ConfigureAwait(false);
            page.Error = localizer["Error." + exception.ReasonCode].ResourceNotFound ? localizer["Error.Booking.Generic"] : localizer["Error." + exception.ReasonCode];
            Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
            return View("Manage", page);
        }

        return Redirect($"/book/{business.Slug}/booking/{token}?cancelled=true");
    }

    // ------------------------------------------------------------------ Steps

    private async Task<PublicBookingPage> BuildAsync(
        PublicCatalogue catalogue, PublicChoiceForm choice, DateOnly? browse, string? error, CancellationToken cancellationToken)
    {
        var configuration = catalogue.Configuration;
        var steps = Steps(catalogue);
        var service = catalogue.Service(choice.Service);
        if (service is not null && !Offered(catalogue, steps).Any(s => s.PublicId == service.PublicId))
        {
            service = null;
        }

        if (service is null)
        {
            choice.Service = null;
        }

        // Single choices are made for the customer; a choice that no longer applies is dropped.
        if (service is not null)
        {
            var staffOptions = catalogue.StaffFor(service);
            if (!service.NeedsStaff || service.IsSession || staffOptions.Count == 0)
            {
                choice.Staff = null;
            }
            else if (staffOptions.Count == 1 && choice.Staff is null && !steps.Contains(PublicStep.Staff))
            {
                choice.Staff = configuration.AllowAnyStaff ? AnyChoice : staffOptions[0].PublicId.ToString();
            }

            var resourceOptions = catalogue.ResourcesFor(service);
            if (service.IsSession || resourceOptions.Count == 0)
            {
                choice.Resource = null;
            }

            if (!(configuration.VariableDuration && configuration.CustomerSelectsDuration) || service.IsSession)
            {
                choice.Duration = null;
            }

            if (service.IsSession)
            {
                choice.Start = null;
            }
            else
            {
                choice.Session = null;
                choice.Places = null;
            }
        }

        var page = new PublicBookingPage
        {
            Catalogue = catalogue,
            Choice = choice,
            Step = NextStep(catalogue, steps, service, choice),
            Term = (key, plural) => Term(catalogue, key, plural),
            Error = error,
        };
        page.Summary = Summary(page, steps, service);

        switch (page.Step)
        {
            case PublicStep.Service or PublicStep.Class:
                page.Services = Offered(catalogue, steps, page.Step);
                break;
            case PublicStep.Staff:
                var any = configuration.AllowAnyStaff ? new[] { (Link(page, choice, c => c.Staff = AnyChoice), localizer["Public.AnyStaff", Term(catalogue, "Term.Staff", false)].Value) } : [];
                page.StaffOptions = [.. any, .. catalogue.StaffFor(service!).Select(s => (Link(page, choice, c => c.Staff = s.PublicId.ToString()), s.Name))];
                break;
            case PublicStep.Resource:
                var anyResource = configuration.AllowAnyResource
                    ? new[] { (Link(page, choice, c => c.Resource = AnyChoice), localizer["Public.AnyResource", Term(catalogue, "Term.Resource", false)].Value, (string?)null) }
                    : [];
                page.ResourceOptions = [.. anyResource, .. catalogue.ResourcesFor(service!).Select(r => (Link(page, choice, c => c.Resource = r.PublicId.ToString()), r.Name,
                    r.Capacity > 1 ? localizer["Public.UpTo", r.Capacity].Value : null))];
                break;
            case PublicStep.Duration:
                var durations = new List<(string, int)>();
                for (var m = configuration.MinDurationMinutes; m <= configuration.MaxDurationMinutes && durations.Count < 48; m += Math.Max(5, configuration.DurationStepMinutes))
                {
                    var minutes = m;
                    durations.Add((Link(page, choice, c => c.Duration = minutes), minutes));
                }

                page.DurationOptions = durations;
                break;
            case PublicStep.Time:
                await TimesAsync(page, service!, browse, cancellationToken).ConfigureAwait(false);
                break;
            case PublicStep.Participants:
                var session = await SessionAsync(catalogue, choice, cancellationToken).ConfigureAwait(false);
                var max = Math.Min(session?.PlacesLeft ?? 1, Math.Min(service!.Capacity, 10));
                page.PlaceOptions = [.. Enumerable.Range(1, Math.Max(1, max)).Select(n => (Link(page, choice, c => c.Places = n), n))];
                break;
            case PublicStep.Details:
                page.Fields = service!.IsSession ? null : new CustomFieldsModel
                {
                    Definitions = catalogue.Fields,
                    NamePrefix = "Details.Fields",
                    IdPrefix = "details_field_",
                    Culture = Culture,
                    FallbackCulture = catalogue.Business.DefaultCulture,
                };
                page.AsksAddress = configuration.CustomerPremises && !service.IsSession;
                page.AddressRequired = page.AsksAddress && configuration.CustomerAddressRequired;
                break;
        }

        return page;
    }

    /// <summary>The template's steps as this page runs them; a missing choice the engine needs is asked anyway.</summary>
    private static List<PublicStep> Steps(PublicCatalogue catalogue)
    {
        var steps = new List<PublicStep>();
        foreach (var step in catalogue.Resolved.Template.PublicBookingSteps)
        {
            var mapped = step switch
            {
                PublicBookingStep.Service => PublicStep.Service,
                PublicBookingStep.Class => PublicStep.Class,
                PublicBookingStep.Resource => PublicStep.Resource,
                PublicBookingStep.Staff => PublicStep.Staff,
                PublicBookingStep.Duration => PublicStep.Duration,
                PublicBookingStep.Date or PublicBookingStep.DateTime => PublicStep.Time,
                PublicBookingStep.Participants => PublicStep.Participants,
                PublicBookingStep.Recipient => PublicStep.Recipient,
                PublicBookingStep.Details => PublicStep.Details,
                _ => PublicStep.Review,
            };
            if (!steps.Contains(mapped))
            {
                steps.Add(mapped);
            }
        }

        if (!steps.Contains(PublicStep.Service) && !steps.Contains(PublicStep.Class))
        {
            steps.Insert(0, PublicStep.Service);
        }

        var time = steps.IndexOf(PublicStep.Time);
        if (time < 0)
        {
            time = Math.Max(0, steps.IndexOf(PublicStep.Details));
            steps.Insert(time, PublicStep.Time);
        }

        // The engine needs a named staff member when "any" is not allowed.
        if (!steps.Contains(PublicStep.Staff) && !catalogue.Configuration.AllowAnyStaff)
        {
            steps.Insert(steps.IndexOf(PublicStep.Time), PublicStep.Staff);
        }

        steps.Remove(PublicStep.Review);
        steps.Remove(PublicStep.Details);
        steps.Add(PublicStep.Details);
        return steps;
    }

    /// <summary>
    /// The services offered on a service or class step. When the template has both, the class step offers the group
    /// services and the service step the others; otherwise the one step offers every service.
    /// </summary>
    private static IReadOnlyList<PublicService> Offered(PublicCatalogue catalogue, List<PublicStep> steps, PublicStep? step = null)
    {
        var both = steps.Contains(PublicStep.Service) && steps.Contains(PublicStep.Class);
        return step switch
        {
            PublicStep.Class when both => [.. catalogue.Services.Where(s => s.IsSession)],
            PublicStep.Service when both => [.. catalogue.Services.Where(s => !s.IsSession)],
            _ => catalogue.Services,
        };
    }

    private static PublicStep NextStep(PublicCatalogue catalogue, List<PublicStep> steps, PublicService? service, PublicChoiceForm choice)
    {
        var configuration = catalogue.Configuration;
        foreach (var step in steps)
        {
            var open = step switch
            {
                PublicStep.Service or PublicStep.Class => service is null,
                PublicStep.Staff => service is { IsSession: false, NeedsStaff: true } && catalogue.StaffFor(service).Count > 0 && choice.Staff is null,
                PublicStep.Resource => service is { IsSession: false } && catalogue.ResourcesFor(service).Count > 0 && choice.Resource is null,
                PublicStep.Duration => service is { IsSession: false } && configuration.VariableDuration && configuration.CustomerSelectsDuration && choice.Duration is null,
                PublicStep.Time => service is not null && (service.IsSession ? choice.Session is null : choice.Start is null),
                PublicStep.Participants => service is { IsSession: true } && configuration.AllowMultiplePlaces && choice.Places is null,
                PublicStep.Recipient => configuration.UsesRecipients && !choice.RecipientAnswered,
                _ => false,
            };
            if (open)
            {
                return step;
            }
        }

        return PublicStep.Details;
    }

    private async Task TimesAsync(PublicBookingPage page, PublicService service, DateOnly? browse, CancellationToken cancellationToken)
    {
        var catalogue = page.Catalogue;
        var zone = BookingClock.Zone(catalogue.Configuration.TimeZoneId);
        var now = clock.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(now.AddMinutes(catalogue.Configuration.MinNoticeMinutes), zone));
        var last = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(now.AddDays(catalogue.Configuration.MaxAdvanceDays), zone));
        var from = browse is { } b && b >= today && b <= last ? b : today;
        var to = from.AddDays(6) < last ? from.AddDays(6) : last;
        page.FromDate = from;
        page.PreviousUrl = from > today ? page.Url(page.Choice, from.AddDays(-7) < today ? today : from.AddDays(-7)) : null;
        page.NextUrl = to < last ? page.Url(page.Choice, to.AddDays(1)) : null;

        var days = new SortedDictionary<DateOnly, List<PublicTime>>();
        var choice = page.Choice.ToChoice();
        if (service.IsSession)
        {
            var sessions = await booking.ListSessionsAsync(catalogue, choice, BookingClock.ToUtc(from.ToDateTime(TimeOnly.MinValue), zone),
                BookingClock.ToUtc(to.AddDays(1).ToDateTime(TimeOnly.MinValue), zone), cancellationToken).ConfigureAwait(false);
            foreach (var session in sessions)
            {
                var local = TimeZoneInfo.ConvertTimeFromUtc(session.StartUtc, zone);
                var detail = localizer["Public.PlacesLeft", session.PlacesLeft].Value + (session.StaffName is null ? string.Empty : " · " + session.StaffName);
                Day(days, local).Add(new PublicTime(session.StartUtc, local.ToString("t", CultureInfo.CurrentCulture),
                    Link(page, page.Choice, c => c.Session = session.PublicId), detail));
            }
        }
        else
        {
            try
            {
                var slots = await booking.FindTimesAsync(catalogue, choice, from, to, cancellationToken).ConfigureAwait(false);
                foreach (var slot in slots)
                {
                    var local = TimeZoneInfo.ConvertTimeFromUtc(slot.StartUtc, zone);
                    var start = new DateTimeOffset(slot.StartUtc, TimeSpan.Zero).ToUnixTimeSeconds();
                    Day(days, local).Add(new PublicTime(slot.StartUtc, local.ToString("t", CultureInfo.CurrentCulture),
                        Link(page, page.Choice, c => c.Start = start), null));
                }
            }
            catch (DomainValidationException exception)
            {
                page.Error = Message(catalogue, exception);
            }
        }

        page.Days = [.. days.Select(d => new PublicDay(d.Key, d.Value))];
    }

    private static List<PublicTime> Day(SortedDictionary<DateOnly, List<PublicTime>> days, DateTime local)
    {
        var date = DateOnly.FromDateTime(local);
        if (!days.TryGetValue(date, out var list))
        {
            list = [];
            days[date] = list;
        }

        return list;
    }

    private async Task<PublicSession?> SessionAsync(PublicCatalogue catalogue, PublicChoiceForm choice, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var sessions = await booking.ListSessionsAsync(catalogue, choice.ToChoice() with { Places = 1 }, now, now.AddDays(catalogue.Configuration.MaxAdvanceDays), cancellationToken)
            .ConfigureAwait(false);
        return sessions.FirstOrDefault(s => s.PublicId == choice.Session);
    }

    private List<PublicSummaryRow> Summary(PublicBookingPage page, List<PublicStep> steps, PublicService? service)
    {
        var rows = new List<PublicSummaryRow>();
        var catalogue = page.Catalogue;
        var choice = page.Choice;
        if (service is null)
        {
            return rows;
        }

        var reset = new PublicChoiceForm();
        rows.Add(new PublicSummaryRow(Term(catalogue, "Term.Service", false), service.Name, page.Url(reset)));
        if (choice.Resource is { } resource && steps.Contains(PublicStep.Resource))
        {
            var name = resource == AnyChoice ? localizer["Public.AnyResource", Term(catalogue, "Term.Resource", false)].Value
                : catalogue.Resource(Guid.TryParse(resource, out var r) ? r : null)?.Name ?? string.Empty;
            rows.Add(new PublicSummaryRow(Term(catalogue, "Term.Resource", false), name, Link(page, choice, c => { c.Resource = null; c.Start = null; })));
        }

        if (choice.Staff is { } staffChoice && steps.Contains(PublicStep.Staff))
        {
            var name = staffChoice == AnyChoice ? localizer["Public.AnyStaff", Term(catalogue, "Term.Staff", false)].Value
                : catalogue.StaffMember(Guid.TryParse(staffChoice, out var s) ? s : null)?.Name ?? string.Empty;
            rows.Add(new PublicSummaryRow(Term(catalogue, "Term.Staff", false), name, Link(page, choice, c => { c.Staff = null; c.Start = null; })));
        }

        if (choice.Duration is { } duration)
        {
            rows.Add(new PublicSummaryRow(localizer["Public.Length"], Minutes(duration), Link(page, choice, c => { c.Duration = null; c.Start = null; })));
        }

        var when = choice.ToChoice().StartUtc;
        if (when is { } start)
        {
            rows.Add(new PublicSummaryRow(localizer["Public.When"], PublicBookingPage.LocalTime(start, catalogue.Configuration.TimeZoneId, "f"),
                Link(page, choice, c => c.Start = null)));
        }

        if (choice.Places is { } places && service.IsSession)
        {
            rows.Add(new PublicSummaryRow(localizer["Public.Places"], places.ToString(CultureInfo.CurrentCulture), Link(page, choice, c => c.Places = null)));
        }

        if (choice.RecipientAnswered && !string.IsNullOrWhiteSpace(choice.Recipient))
        {
            rows.Add(new PublicSummaryRow(Term(catalogue, "Term.Recipient", false), choice.Recipient.Trim(),
                Link(page, choice, c => { c.RecipientAnswered = false; c.Recipient = null; })));
        }

        return rows;
    }

    // ------------------------------------------------------------------ Details, anti-spam, tokens

    private void ValidateDetails(PublicCatalogue catalogue, PublicBookingPage page, PublicDetailsForm details, out PublicDetails? parsed)
    {
        parsed = null;
        IReadOnlyList<CustomFieldValue> values = [];
        if (page.Fields is { } fields)
        {
            values = CustomFieldReader.Read(fields.Definitions, details.Fields, "Details.Fields", (code, key) => ModelState.AddModelError(key, localizer["Error." + code]));
        }

        PostalAddress? address = null;
        if (page.AsksAddress)
        {
            var given = !string.IsNullOrWhiteSpace(details.AddressLine1) || !string.IsNullOrWhiteSpace(details.PostalCode);
            if (given || page.AddressRequired)
            {
                if (string.IsNullOrWhiteSpace(details.AddressLine1))
                {
                    ModelState.AddModelError("Details.AddressLine1", localizer["Validation.Required", localizer["Field.AddressLine1"]]);
                }

                if (string.IsNullOrWhiteSpace(details.PostalCode))
                {
                    ModelState.AddModelError("Details.PostalCode", localizer["Validation.Required", localizer["Field.PostalCode"]]);
                }

                address = new PostalAddress(details.AddressLine1?.Trim() ?? string.Empty, Blank(details.AddressLine2), details.City?.Trim() ?? string.Empty, null,
                    details.PostalCode?.Trim().ToUpperInvariant(), CountryFor(catalogue.Business));
            }
        }

        if (ModelState.IsValid)
        {
            parsed = new PublicDetails(details.Name!.Trim(), details.Email!.Trim(), Blank(details.Phone), Culture, address, values);
        }
    }

    private bool IsSpam(PublicDetailsForm details, bool checkTime)
    {
        if (!string.IsNullOrEmpty(details.Website))
        {
            return true;
        }

        if (!checkTime)
        {
            return false;
        }

        try
        {
            var issued = new DateTime(long.Parse(_issued.Unprotect(details.Issued ?? string.Empty), CultureInfo.InvariantCulture), DateTimeKind.Utc);
            var age = clock.GetUtcNow().UtcDateTime - issued;
            return age < TimeSpan.FromSeconds(MinimumSecondsToSubmit) || age > TimeSpan.FromHours(4);
        }
        catch (Exception exception) when (exception is System.Security.Cryptography.CryptographicException or FormatException or OverflowException)
        {
            return true;
        }
    }

    private RedirectResult Refused(PublicCatalogue catalogue, PublicChoiceForm choice)
    {
        TempData["kb-public-error"] = "Error.PublicBooking.NotAccepted";
        return Redirect("/book/" + catalogue.Business.Slug + choice.Query());
    }

    private string Issue() => _issued.Protect(clock.GetUtcNow().UtcDateTime.Ticks.ToString(CultureInfo.InvariantCulture));

    private static PublicPaymentState PaymentState(Application.Payments.PaymentCheckout checkout) => checkout.StatusCode switch
    {
        CheckoutStatus.Pending => PublicPaymentState.Waiting,
        CheckoutStatus.Paid when checkout.AppointmentStatusCode == AppointmentStatusCatalogue.Reserved => PublicPaymentState.Waiting,
        CheckoutStatus.Paid when checkout.AppointmentStatusCode != AppointmentStatusCatalogue.Cancelled => PublicPaymentState.Confirmed,
        CheckoutStatus.Refunded or CheckoutStatus.Paid => PublicPaymentState.Refunded,
        _ => PublicPaymentState.NotPaid,
    };

    private Uri AbsoluteUrl(string path) => AppUrl.Absolute(Request, settings, path);

    private string PaymentToken(int tenantId, long checkoutId) =>
        _payment.Protect(tenantId.ToString(CultureInfo.InvariantCulture) + "." + checkoutId.ToString(CultureInfo.InvariantCulture));

    private async Task<(PublicBusiness Business, long CheckoutId)> ReadPaymentTokenAsync(string slug, string token, CancellationToken cancellationToken)
    {
        var business = await booking.FindBusinessAsync(slug, cancellationToken).ConfigureAwait(false);
        string payload;
        try
        {
            payload = _payment.Unprotect(token);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            throw new NotFoundException();
        }

        var parts = payload.Split('.');
        if (parts.Length != 2 || !int.TryParse(parts[0], CultureInfo.InvariantCulture, out var tenantId) || tenantId != business.TenantId
            || !long.TryParse(parts[1], CultureInfo.InvariantCulture, out var checkoutId))
        {
            throw new NotFoundException();
        }

        return (business, checkoutId);
    }

    private string ManageToken(int tenantId, long appointmentId, long customerId) =>
        _manage.Protect(string.Join('.', tenantId.ToString(CultureInfo.InvariantCulture), appointmentId.ToString(CultureInfo.InvariantCulture),
            customerId.ToString(CultureInfo.InvariantCulture)));

    private async Task<(PublicBusiness Business, long AppointmentId, long CustomerId)> ReadTokenAsync(string slug, string token, CancellationToken cancellationToken)
    {
        var business = await booking.FindBusinessAsync(slug, cancellationToken).ConfigureAwait(false);
        string payload;
        try
        {
            payload = _manage.Unprotect(token);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            throw new NotFoundException();
        }

        var parts = payload.Split('.');
        if (parts.Length != 3 || !int.TryParse(parts[0], CultureInfo.InvariantCulture, out var tenantId) || tenantId != business.TenantId
            || !long.TryParse(parts[1], CultureInfo.InvariantCulture, out var appointmentId) || !long.TryParse(parts[2], CultureInfo.InvariantCulture, out var customerId))
        {
            throw new NotFoundException();
        }

        return (business, appointmentId, customerId);
    }

    private async Task<PublicBookingResultPage> ResultPageAsync(
        PublicBusiness business, PublicBookingView view, string token, bool booked, bool cancelled, CancellationToken cancellationToken)
    {
        var catalogue = await booking.GetCatalogueAsync(business, cancellationToken).ConfigureAwait(false);
        return new PublicBookingResultPage
        {
            Business = business,
            Booking = view,
            ManageUrl = $"{Request.Scheme}://{Request.Host}/book/{business.Slug}/booking/{token}",
            Term = (key, plural) => Term(catalogue, key, plural),
            JustBooked = booked,
            JustCancelled = cancelled,
        };
    }

    // ------------------------------------------------------------------ Helpers

    private async Task<PublicCatalogue> CatalogueAsync(string slug, CancellationToken cancellationToken)
    {
        var business = await booking.FindBusinessAsync(slug, cancellationToken).ConfigureAwait(false);
        var catalogue = await booking.GetCatalogueAsync(business, cancellationToken).ConfigureAwait(false);
        ViewData["Title"] = business.DisplayName;
        ViewData["Business"] = business.DisplayName;
        if (TempData["kb-public-error"] is string error)
        {
            ViewData["PublicError"] = localizer[error].Value;
        }

        return catalogue;
    }

    private async Task<IActionResult> TimeTakenAsync(PublicCatalogue catalogue, PublicChoiceForm choice, BookerException exception, CancellationToken cancellationToken)
    {
        choice.Start = null;
        choice.Session = null;
        var page = await BuildAsync(catalogue, choice, null, Message(catalogue, exception), cancellationToken).ConfigureAwait(false);
        Response.StatusCode = StatusCodes.Status409Conflict;
        return View("Index", page);
    }

    /// <summary>The price, and whether the deposit or prepayment it needs can be taken online now.</summary>
    private async Task QuoteForReviewAsync(PublicBookingPage page, PublicCatalogue catalogue, PublicChoiceForm choice, CancellationToken cancellationToken)
    {
        page.Quote = await booking.QuoteAsync(catalogue, choice.ToChoice(), cancellationToken).ConfigureAwait(false);
        if (page.Quote.Deposit > 0)
        {
            page.CanPay = await payments.CanAcceptPaymentsAsync(catalogue.Business.TenantId, cancellationToken).ConfigureAwait(false);
            if (!page.CanPay)
            {
                page.Error = localizer["Error.PublicBooking.PaymentUnavailable"];
            }
        }
    }

    private static PublicBookingPage Reviewing(PublicBookingPage page, PublicDetailsForm details)
    {
        var reviewing = new PublicBookingPage
        {
            Catalogue = page.Catalogue,
            Choice = page.Choice,
            Step = PublicStep.Review,
            Term = page.Term,
            Summary = page.Summary,
            Details = details,
            Fields = page.Fields,
            AsksAddress = page.AsksAddress,
            AddressRequired = page.AddressRequired,
            Quote = page.Quote,
            CanPay = page.CanPay,
            Error = page.Error,
        };
        return reviewing;
    }

    private string Message(PublicCatalogue catalogue, BookerException exception)
    {
        var code = exception switch
        {
            BookingConflictException or CapacityExceededException => "PublicBooking.TimeTaken",
            _ => exception.ReasonCode,
        };
        var text = localizer["Error." + code, Term(catalogue, "Term.Staff", false), Term(catalogue, "Term.Resource", false)];
        return text.ResourceNotFound ? localizer["Error.Booking.Generic"] : text;
    }

    private string Term(PublicCatalogue catalogue, string key, bool plural)
    {
        var term = terminology.Resolve(catalogue.Resolved, key, Culture);
        return plural ? term.Forms.Plural : term.Forms.Singular;
    }

    private string Minutes(int minutes) =>
        minutes % 60 == 0 ? localizer["Public.Hours", minutes / 60].Value
        : minutes > 60 ? localizer["Public.HoursMinutes", minutes / 60, minutes % 60].Value
        : localizer["Public.Minutes", minutes].Value;

    private static string Link(PublicBookingPage page, PublicChoiceForm choice, Action<PublicChoiceForm> change)
    {
        var next = choice.Clone();
        change(next);
        return page.Url(next);
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string CountryFor(PublicBusiness business) => business.DefaultCulture.Length >= 5 ? business.DefaultCulture[^2..].ToUpperInvariant() : "GB";
}
