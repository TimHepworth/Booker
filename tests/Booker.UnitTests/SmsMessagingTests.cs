using System.Net;
using System.Text;
using Booker.Application.Notifications;
using Booker.Domain.Messaging;
using Booker.Infrastructure.Sms;
using Microsoft.Extensions.Options;

namespace Booker.UnitTests;

/// <summary>Phase 12: phone numbers, message wording, the send-time checks and the Twilio adapter (with a scripted HTTP handler).</summary>
public sealed class SmsMessagingTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ------------------------------------------------------------------ Phone numbers

    [Theory]
    [InlineData("07700 900123", "GB", "+447700900123")]
    [InlineData("+44 (0)7700 900123", "GB", "+447700900123")]
    [InlineData("0044 7700-900123", "GB", "+447700900123")]
    [InlineData("06 12 34 56 78", "FR", "+33612345678")]
    [InlineData("+33 (0)6 12 34 56 78", "FR", "+33612345678")]
    [InlineData("+1 415 555 2671", "GB", "+14155552671")]
    [InlineData("12345", "GB", null)]
    [InlineData("call me", "GB", null)]
    [InlineData("", "GB", null)]
    [InlineData(null, "GB", null)]
    public void Numbers_are_sent_in_international_form(string? raw, string country, string? expected) =>
        Assert.Equal(expected, PhoneNumbers.ToE164(raw, country));

    [Theory]
    [InlineData("fr-FR", "FR")]
    [InlineData("fr-CA", "FR")]
    [InlineData("en-GB", "GB")]
    [InlineData(null, "GB")]
    public void A_business_number_without_country_code_follows_the_business_language(string? culture, string country) =>
        Assert.Equal(country, PhoneNumbers.CountryFromCulture(culture));

    // ------------------------------------------------------------------ Wording

    [Fact]
    public void Tokens_are_filled_in_the_appointments_time_zone_and_language()
    {
        var start = new DateTime(2030, 6, 4, 13, 30, 0, DateTimeKind.Utc); // 14:30 in London (summer time)
        var en = SmsMessageFormatter.AppointmentValues("Studio K", start, "Europe/London", "en-GB", "Robin Taylor", null, "Alex Morgan");
        Assert.Equal(
            "Hi Alex, Studio K: Tue 4 Jun at 14:30 with Robin.",
            SmsMessageFormatter.Render("Hi {CustomerFirstName}, {BusinessName}: {Date} at {Time} with {StaffFirstName}.", en));

        var fr = SmsMessageFormatter.AppointmentValues("Studio K", start, "Europe/Paris", "fr-FR", null, "Camille", "Camille Durand");
        Assert.Equal("mardi 4 juin à 15h30", SmsMessageFormatter.Render("{Date} à {Time}", fr));

        // A missing value leaves no double space; an unknown token stays visible for the owner to fix.
        Assert.Equal("With {Nobody} today", SmsMessageFormatter.Render("With {StaffFirstName} {Nobody} today", fr));
    }

    [Fact]
    public void The_preview_shows_characters_encoding_segments_and_credits()
    {
        var start = new DateTime(2030, 6, 4, 13, 30, 0, DateTimeKind.Utc);
        var preview = SmsSettingsService.Preview("Rappel : rendez-vous le {Date} à {Time}", "fr-FR", "Studio K", start, "Europe/Paris");
        Assert.Equal("Rappel : rendez-vous le mardi 4 juin à 15h30", preview.Text);
        Assert.Equal(SmsEncoding.Gsm7, preview.Info.Encoding); // à is in the GSM alphabet
        Assert.Equal(1, preview.Info.Credits);

        var unicode = SmsSettingsService.Preview("À bientôt {CustomerFirstName} 👋", "fr-FR", "Studio K", start, "Europe/Paris");
        Assert.Equal(SmsEncoding.Ucs2, unicode.Info.Encoding);
        Assert.Contains("ô", unicode.Info.NonGsmCharacters);
    }

    [Theory]
    [InlineData("KeyBooker", true)]
    [InlineData("Salon 42", true)]
    [InlineData("AB", false)]
    [InlineData("TwelveChars1", false)]
    [InlineData("12345678", false)]
    [InlineData("Café", false)]
    public void Sender_ids_are_3_to_11_letters_digits_or_spaces_with_a_letter(string senderId, bool valid) =>
        Assert.Equal(valid, SmsSettingsService.IsValidSenderId(senderId));

    // ------------------------------------------------------------------ Checks immediately before sending

    private static readonly DateTime Now = new(2030, 6, 4, 8, 0, 0, DateTimeKind.Utc);

    private static SmsNotificationContext Context(string kind = NotificationKinds.Reminder) => new(
        1, kind, 10, 20, 3, Now.AddHours(2), Now.AddHours(1), 1, "Studio K", "en-GB", Now.AddHours(2), "Europe/London", "Confirmed", "Alex", "Alex Morgan",
        "07700 900123", true, false, true, "Robin", null, true, true, "en-GB", "Reminder {Time}", null, null, null);

    [Fact]
    public void A_valid_reminder_is_sent()
    {
        Assert.Null(NotificationDispatcher.SkipReason(Context(), "+447700900123", Now));
    }

    [Fact]
    public void Changed_circumstances_stop_a_message()
    {
        var context = Context();
        Assert.Equal("Disabled", NotificationDispatcher.SkipReason(context with { KindEnabled = false }, "+447700900123", Now));
        Assert.Equal("RuleRemoved", NotificationDispatcher.SkipReason(context with { RuleActive = false }, "+447700900123", Now));
        Assert.Equal("AppointmentMissing", NotificationDispatcher.SkipReason(context with { AppointmentStatus = null }, "+447700900123", Now));
        Assert.Equal("AppointmentNotActive", NotificationDispatcher.SkipReason(context with { AppointmentStatus = "Cancelled" }, "+447700900123", Now));
        Assert.Equal("NotAttending", NotificationDispatcher.SkipReason(context with { IsAttending = false }, "+447700900123", Now));
        Assert.Equal("AppointmentMoved", NotificationDispatcher.SkipReason(context with { CurrentStartUtc = Now.AddHours(3) }, "+447700900123", Now));
        Assert.Equal("Stale", NotificationDispatcher.SkipReason(context, "+447700900123", Now.AddMinutes(61)));
        Assert.Equal("AppointmentPassed", NotificationDispatcher.SkipReason(context, "+447700900123", Now.AddHours(3)));
        Assert.Equal("OptedOut", NotificationDispatcher.SkipReason(context with { CustomerAcceptsSms = false }, "+447700900123", Now));
        Assert.Equal("OptedOut", NotificationDispatcher.SkipReason(context with { CustomerArchived = true }, "+447700900123", Now));
        Assert.Equal("NoValidNumber", NotificationDispatcher.SkipReason(context, null, Now));

        // A cancellation message is for a cancelled appointment, by definition.
        Assert.Null(NotificationDispatcher.SkipReason(
            Context(NotificationKinds.Cancellation) with { AppointmentStatus = "Cancelled", IsAttending = false }, "+447700900123", Now));
    }

    // ------------------------------------------------------------------ The Twilio adapter

    private sealed class ScriptedHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }

        public string? Form { get; private set; }

        public bool Throw { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            Form = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            if (Throw)
            {
                throw new HttpRequestException("network down");
            }

            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private static readonly TwilioOptions Settings = new()
    {
        AccountSid = "ACtest00000000000000000000000000",
        AuthToken = "test_auth_token",
        FromNumber = "+447700900000",
    };

    private static (TwilioSmsProvider Provider, ScriptedHandler Handler) Twilio(HttpStatusCode status, string body, bool fail = false, TwilioOptions? settings = null)
    {
        var handler = new ScriptedHandler(status, body) { Throw = fail };
        return (new TwilioSmsProvider(new HttpClient(handler), Options.Create(settings ?? Settings)), handler);
    }

    private static SmsSubmitRequest Request(string? from = null) =>
        new("+447700900123", "Reminder: 14:30", from, new Uri("https://www.keybooker.com/webhooks/sms/twilio"), "kb-sms-1-2-1");

    [Fact]
    public async Task Twilio_receives_the_message_with_smart_encoding_off_and_a_status_callback()
    {
        var (twilio, handler) = Twilio(HttpStatusCode.Created, """{"sid":"SM123","status":"queued","num_segments":"1"}""");
        var result = await twilio.SubmitAsync(Request(), Ct);

        Assert.Equal(new SmsSubmitResult(true, "SM123", null), result);
        Assert.Equal(HttpMethod.Post, handler.Request!.Method);
        Assert.Equal("https://api.twilio.com/2010-04-01/Accounts/ACtest00000000000000000000000000/Messages.json", handler.Request.RequestUri!.ToString());
        Assert.Equal("Basic", handler.Request.Headers.Authorization!.Scheme);
        Assert.Contains("To=%2B447700900123", handler.Form, StringComparison.Ordinal);
        Assert.Contains("SmartEncoded=false", handler.Form, StringComparison.Ordinal);
        Assert.Contains("From=%2B447700900000", handler.Form, StringComparison.Ordinal);
        Assert.Contains("StatusCallback=https%3A%2F%2Fwww.keybooker.com%2Fwebhooks%2Fsms%2Ftwilio", handler.Form, StringComparison.Ordinal);

        // The business's sender id replaces the default number.
        var (named, namedHandler) = Twilio(HttpStatusCode.Created, """{"sid":"SM124"}""");
        await named.SubmitAsync(Request("StudioK"), Ct);
        Assert.Contains("From=StudioK", namedHandler.Form, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Twilio_refusals_are_permanent_and_outages_are_temporary()
    {
        var (invalid, _) = Twilio(HttpStatusCode.BadRequest, """{"code":21211,"message":"Invalid 'To' Phone Number","status":400}""");
        Assert.Equal(new SmsSubmitResult(false, null, "21211"), await invalid.SubmitAsync(Request(), Ct));

        var (stopped, _) = Twilio(HttpStatusCode.BadRequest, """{"code":21610,"message":"Attempt to send to unsubscribed recipient","status":400}""");
        Assert.True((await stopped.SubmitAsync(Request(), Ct)).RecipientOptedOut);

        foreach (var status in new[] { HttpStatusCode.TooManyRequests, HttpStatusCode.InternalServerError, HttpStatusCode.ServiceUnavailable, HttpStatusCode.Unauthorized })
        {
            var (down, _) = Twilio(status, "{}");
            await Assert.ThrowsAsync<SmsProviderUnavailableException>(() => down.SubmitAsync(Request(), Ct));
        }

        var (network, _) = Twilio(HttpStatusCode.OK, "{}", fail: true);
        await Assert.ThrowsAsync<SmsProviderUnavailableException>(() => network.SubmitAsync(Request(), Ct));

        var (unconfigured, _) = Twilio(HttpStatusCode.OK, "{}", settings: new TwilioOptions());
        await Assert.ThrowsAsync<SmsProviderUnavailableException>(() => unconfigured.SubmitAsync(Request(), Ct));
    }

    [Theory]
    [InlineData("delivered", "3", "Delivered", 3)]
    [InlineData("undelivered", "2", "Undelivered", 2)]
    [InlineData("failed", "2", "Failed", 0)]
    [InlineData("sending", "1", "Submitted", 1)]
    public async Task Twilio_status_gives_the_billed_segments(string twilioStatus, string segments, string status, int billed)
    {
        var (twilio, handler) = Twilio(HttpStatusCode.OK, $$"""{"sid":"SM9","status":"{{twilioStatus}}","num_segments":"{{segments}}","error_code":null}""");
        var result = await twilio.GetStatusAsync("SM9", Ct);
        Assert.Equal(new SmsStatusResult("SM9", status, twilioStatus, billed, null), result);
        Assert.EndsWith("/Messages/SM9.json", handler.Request!.RequestUri!.AbsolutePath, StringComparison.Ordinal);
    }

    [Fact]
    public void Twilio_callbacks_are_checked_against_its_signature_and_account()
    {
        var (twilio, _) = Twilio(HttpStatusCode.OK, "{}");
        var url = new Uri("https://www.keybooker.com/webhooks/sms/twilio");
        var form = new Dictionary<string, string>
        {
            ["AccountSid"] = Settings.AccountSid!,
            ["MessageSid"] = "SM123",
            ["MessageStatus"] = "undelivered",
            ["ErrorCode"] = "30003",
        };
        var signature = TwilioSmsProvider.Sign(Settings.AuthToken!, url, form);

        Assert.True(twilio.TryParseStatusCallback(url, form, signature, out var status));
        Assert.Equal(new SmsStatusResult("SM123", SmsStatuses.Undelivered, "undelivered", null, "30003"), status);

        Assert.False(twilio.TryParseStatusCallback(url, form, null, out _));
        Assert.False(twilio.TryParseStatusCallback(new Uri("https://evil.example/webhooks/sms/twilio"), form, signature, out _));
        var tampered = new Dictionary<string, string>(form) { ["MessageStatus"] = "delivered" };
        Assert.False(twilio.TryParseStatusCallback(url, tampered, signature, out _));
        var otherAccount = new Dictionary<string, string>(form) { ["AccountSid"] = "ACother" };
        Assert.False(twilio.TryParseStatusCallback(url, otherAccount, TwilioSmsProvider.Sign(Settings.AuthToken!, url, otherAccount), out _));
    }

    [Fact]
    public void The_signature_matches_Twilios_published_example()
    {
        // The vector of Twilio's own request-validator tests (twilio-python, tests/unit/test_request_validator.py).
        var url = new Uri("https://mycompany.com/myapp.php?foo=1&bar=2");
        var form = new Dictionary<string, string>
        {
            ["CallSid"] = "CA1234567890ABCDE",
            ["Caller"] = "+14158675309",
            ["Digits"] = "1234",
            ["From"] = "+14158675309",
            ["To"] = "+18005551212",
        };
        Assert.Equal("RSOYDt4T1cUTdK1PDd93/VVr8B8=", TwilioSmsProvider.Sign("12345", url, form));
    }
}
