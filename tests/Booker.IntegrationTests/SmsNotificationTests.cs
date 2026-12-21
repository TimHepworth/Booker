using System.Globalization;
using System.Net;
using Booker.Application.Booking;
using Booker.Application.Entitlements;
using Booker.Application.Management;
using Booker.Application.Notifications;
using Booker.Application.Payments;
using Booker.Application.Sms;
using Booker.Domain.Exceptions;
using Booker.Infrastructure.Email;
using Booker.Infrastructure.Sms;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>
/// Phase 12, SMS messaging (spec §26–§30) against SQL Server with a scripted provider: confirmations, reminders,
/// cancellations and reschedules from booking events; checks immediately before sending; credits held, consumed,
/// returned and settled against the provider's billed segments; delivery callbacks; opt-out; low-balance alerts;
/// automatic top-up; and tenant isolation. Each test drives the notification pass for its own business only, so
/// tests can run side by side.
/// </summary>
public sealed class SmsNotificationTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private StripeTestKit Kit => new(sql);

    private IServiceProvider Services => sql.Web.Services;

    private FakeSmsProvider Sms => Services.GetRequiredService<FakeSmsProvider>();

    // ------------------------------------------------------------------ Set-up helpers

    private sealed record SmsBusiness(BookingWorld World, int StaffId, int ServiceId)
    {
        public int TenantId => World.Owner.TenantId;

        public long UserId => World.Owner.UserId;
    }

    private async Task<SmsBusiness> BusinessAsync(string name, int credits, bool reminders = true, bool confirmations = true, bool cancellations = true,
        bool reschedules = true, string? planCode = null)
    {
        var world = await BookingWorld.CreateAsync(Services, name, Ct);
        var staff = await world.StaffAsync("Robin Taylor", Ct);
        var service = await world.ServiceAsync("Consultation", 30, Ct, staffIds: [staff]);
        await using var scope = Services.CreateAsyncScope();
        if (planCode is not null)
        {
            await scope.ServiceProvider.GetRequiredService<SubscriptionService>().ChangePlanAsync(new SubscriptionChange(world.Owner.TenantId, planCode));
        }

        await scope.ServiceProvider.GetRequiredService<SmsSettingsService>().SaveAsync(
            world.Owner.TenantId, new SmsSettingsUpdate(reminders, confirmations, cancellations, reschedules, null), world.Owner.UserId, Ct);
        if (credits > 0)
        {
            await AdjustAsync(world.Owner.TenantId, credits, world.Owner.UserId);
        }

        return new SmsBusiness(world, staff, service);
    }

    private async Task AdjustAsync(int tenantId, int credits, long userId)
    {
        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SmsWalletService>()
            .AdjustAsync(tenantId, credits, "Test credits", userId, "seed-" + Guid.NewGuid().ToString("N"), Ct);
    }

    /// <summary>A UK mobile number of the drama range, unique to the test, and its E.164 form.</summary>
    private static (string Local, string E164) NewNumber()
    {
        var digits = Random.Shared.Next(0, 100000).ToString("D5", CultureInfo.InvariantCulture);
        return ($"07700 9{digits}", $"+4477009{digits}");
    }

    private async Task<long> CustomerAsync(SmsBusiness business, string name, string? phone, bool sms = true, string? culture = null)
    {
        await using var scope = Services.CreateAsyncScope();
        var given = name.Split(' ')[0];
        return await scope.ServiceProvider.GetRequiredService<ICustomerRepository>().CreateAsync(
            business.World.Actor, new CustomerInput(name, given, null, null, phone, culture, sms, true, null), Ct);
    }

    private static DateTime FromNow(TimeSpan offset)
    {
        var at = DateTime.UtcNow + offset;
        return new DateTime(at.Year, at.Month, at.Day, at.Hour, at.Minute / 5 * 5, 0, DateTimeKind.Utc).AddMinutes(5);
    }

    private async Task<BookingResult> BookAsync(SmsBusiness business, long customerId, DateTime startUtc)
    {
        await using var scope = Services.CreateAsyncScope();
        return await BookingWorld.Engine(scope).CreateAsync(
            business.World.Request(startUtc, business.ServiceId, customerId, r => r with { IgnoreWorkingHours = true, StaffIds = [business.StaffId] }), Ct);
    }

    private async Task<int> RunAsync(int tenantId)
    {
        await using var scope = Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<SmsAutomationService>().RunOnceAsync(tenantId, Ct);
    }

    private async Task<SmsBalance> BalanceAsync(int tenantId)
    {
        await using var scope = Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<SmsWalletService>().GetBalanceAsync(tenantId, Ct);
    }

    private async Task AssertReconciledAsync(int tenantId)
    {
        await using var scope = Services.CreateAsyncScope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<SmsWalletService>().ReconcileAsync(tenantId, Ct));
    }

    private Task<int> CountAsync(int tenantId, string kind, string status) =>
        Kit.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.KB_NotificationQueue WHERE TenantId = @p0 AND Kind = @p1 AND StatusCode = @p2", tenantId, kind, status)!;

    /// <summary>Test-only: brings a business's planned reminders forward so they are due now.</summary>
    private Task MakeRemindersDueAsync(int tenantId) =>
        Kit.ExecuteAsync(
            "UPDATE dbo.KB_NotificationQueue SET ScheduledForUtc = DATEADD(SECOND, -1, SYSUTCDATETIME()) WHERE TenantId = @p0 AND Kind = 'Reminder' AND StatusCode = 'Pending'",
            tenantId);

    private async Task<HttpStatusCode> CallbackAsync(string messageSid, string status, string? signature = null, string? errorCode = null, string account = FakeSmsProvider.AccountSid)
    {
        var form = new Dictionary<string, string>
        {
            ["AccountSid"] = account,
            ["MessageSid"] = messageSid,
            ["MessageStatus"] = status,
            ["SmsSid"] = messageSid,
        };
        if (errorCode is not null)
        {
            form["ErrorCode"] = errorCode;
        }

        signature ??= TwilioSmsProvider.Sign(FakeSmsProvider.AuthToken, new Uri("https://www.keybooker.com/webhooks/sms/fake"), form);
        using var http = sql.Web.CreateClient();
        using var content = new FormUrlEncodedContent(form);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/webhooks/sms/fake", UriKind.Relative)) { Content = content };
        request.Headers.Add("X-Twilio-Signature", signature);
        using var response = await http.SendAsync(request, Ct);
        return response.StatusCode;
    }

    // ------------------------------------------------------------------ Confirmations and reminders

    [Theory]
    [InlineData(null)]
    [InlineData("Standard")]
    [InlineData("Professional")]
    public async Task Every_plan_sends_a_confirmation_and_a_reminder_once_and_pays_the_billed_segments(string? plan)
    {
        var business = await BusinessAsync("Sms Plan " + (plan ?? "Free"), 50, planCode: plan);
        var (local, e164) = NewNumber();
        var customer = await CustomerAsync(business, "Alex Morgan", local);
        var start = FromNow(TimeSpan.FromHours(3));
        await BookAsync(business, customer, start);

        // The booking event queues a confirmation; the 2-hour reminder is planned (the 24-hour one would be stale).
        await RunAsync(business.TenantId);
        var confirmation = Assert.Single(Sms.SentTo(e164));
        Assert.Contains("Sms Plan", confirmation.Body, StringComparison.Ordinal);
        Assert.Contains(SmsMessageFormatter.ToLocal(start, "Europe/London").ToString("HH:mm", CultureInfo.InvariantCulture), confirmation.Body, StringComparison.Ordinal);
        Assert.Equal(new Uri("https://www.keybooker.com/webhooks/sms/fake"), confirmation.StatusCallback);
        Assert.Equal(1, await CountAsync(business.TenantId, "Confirmation", "Sent"));
        Assert.Equal(1, await CountAsync(business.TenantId, "Reminder", "Pending"));
        Assert.Equal(1, await Kit.ScalarAsync<int>(
            "SELECT COUNT(*) FROM dbo.KB_NotificationQueue AS q JOIN dbo.KB_SmsReminderRules AS r ON r.TenantId = q.TenantId AND r.SmsReminderRuleId = q.SmsReminderRuleId WHERE q.TenantId = @p0 AND r.LeadMinutes = 120",
            business.TenantId));
        Assert.Equal(new SmsBalance(49, 0, 0, 1), await BalanceAsync(business.TenantId));

        // Running again changes nothing: no second confirmation, no second reminder.
        await RunAsync(business.TenantId);
        Assert.Single(Sms.SentTo(e164));
        Assert.Equal(1, await Kit.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.KB_NotificationQueue WHERE TenantId = @p0 AND Kind = 'Reminder'", business.TenantId));

        // The reminder falls due and is sent once.
        await MakeRemindersDueAsync(business.TenantId);
        await RunAsync(business.TenantId);
        await RunAsync(business.TenantId);
        var sent = Sms.SentTo(e164);
        Assert.Equal(2, sent.Count);
        Assert.StartsWith("Reminder from Sms Plan", sent[1].Body, StringComparison.Ordinal);
        Assert.Equal(1, await CountAsync(business.TenantId, "Reminder", "Sent"));

        // Delivery callbacks: the first is delivered with one billed segment (nothing changes); the provider billed
        // the second as two segments, so one more credit is taken.
        Assert.Equal(HttpStatusCode.OK, await CallbackAsync(sent[0].Id, "sent"));
        Sms.Finish(sent[0].Id, "delivered");
        Assert.Equal(HttpStatusCode.OK, await CallbackAsync(sent[0].Id, "delivered"));
        Sms.Finish(sent[1].Id, "delivered", billedSegments: 2);
        Assert.Equal(HttpStatusCode.OK, await CallbackAsync(sent[1].Id, "delivered"));
        Assert.Equal(HttpStatusCode.OK, await CallbackAsync(sent[1].Id, "delivered")); // repeated: settled once
        Assert.Equal(new SmsBalance(47, 0, 0, 3), await BalanceAsync(business.TenantId));
        Assert.Equal(2, await Kit.ScalarAsync<int>(
            "SELECT COUNT(*) FROM dbo.KB_SmsMessages WHERE TenantId = @p0 AND StatusCode = 'Delivered' AND CreditsSettled = 1", business.TenantId));
        await AssertReconciledAsync(business.TenantId);

        await using var scope = Services.CreateAsyncScope();
        var history = await scope.ServiceProvider.GetRequiredService<SmsSettingsService>().ListHistoryAsync(business.TenantId, Ct);
        Assert.Equal(2, history.Count(h => h.MessageStatus == "Delivered"));
    }

    [Fact]
    public async Task Messages_go_out_in_the_customers_language_and_only_to_customers_who_accept_SMS()
    {
        var business = await BusinessAsync("Sms Langues", 50, reminders: false);
        var (frLocal, frE164) = NewNumber();
        var (noLocal, noE164) = NewNumber();
        var french = await CustomerAsync(business, "Camille Durand", frLocal, culture: "fr-FR");
        var declined = await CustomerAsync(business, "Sam Jones", noLocal, sms: false);
        var noPhone = await CustomerAsync(business, "Jo Smith", null);
        await BookAsync(business, french, FromNow(TimeSpan.FromHours(30)));
        await BookAsync(business, declined, FromNow(TimeSpan.FromHours(31)));
        await BookAsync(business, noPhone, FromNow(TimeSpan.FromHours(32)));

        await RunAsync(business.TenantId);

        var message = Assert.Single(Sms.SentTo(frE164));
        Assert.Contains("rendez-vous", message.Body, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Sms.SentTo(noE164));
        Assert.Equal(1, await Kit.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.KB_NotificationQueue WHERE TenantId = @p0", business.TenantId));
        Assert.Equal(new SmsBalance(49, 0, 0, 1), await BalanceAsync(business.TenantId));
    }

    [Fact]
    public async Task A_business_that_has_not_switched_SMS_on_sends_nothing()
    {
        var business = await BusinessAsync("Sms Off", 50, reminders: false, confirmations: false, cancellations: false, reschedules: false);
        var (local, e164) = NewNumber();
        var customer = await CustomerAsync(business, "Alex Off", local);
        await BookAsync(business, customer, FromNow(TimeSpan.FromHours(3)));

        await RunAsync(business.TenantId);

        Assert.Empty(Sms.SentTo(e164));
        Assert.Equal(0, await Kit.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.KB_NotificationQueue WHERE TenantId = @p0", business.TenantId));
        Assert.Equal(new SmsBalance(50, 0, 0, 0), await BalanceAsync(business.TenantId));
    }

    [Fact]
    public async Task Cancelling_or_moving_an_appointment_withdraws_its_reminders_and_tells_the_customer()
    {
        var business = await BusinessAsync("Sms Changes", 50, confirmations: false);
        var (local, e164) = NewNumber();
        var customer = await CustomerAsync(business, "Alex Change", local);
        var booked = await BookAsync(business, customer, FromNow(TimeSpan.FromHours(3)));
        var cancelled = await BookAsync(business, customer, FromNow(TimeSpan.FromHours(4)));
        await RunAsync(business.TenantId);
        Assert.Equal(2, await CountAsync(business.TenantId, "Reminder", "Pending"));
        Assert.Empty(Sms.SentTo(e164));

        await using (var scope = Services.CreateAsyncScope())
        {
            var engine = BookingWorld.Engine(scope);
            await engine.RescheduleAsync(business.TenantId, business.UserId, booked.AppointmentId, booked.RowVersion, FromNow(TimeSpan.FromHours(5)),
                ignoreWorkingHours: true, cancellationToken: Ct);
            await engine.CancelAsync(business.TenantId, business.UserId, cancelled.AppointmentId, null, cancellationToken: Ct);
        }

        await RunAsync(business.TenantId);

        // Both old reminders are withdrawn; the moved appointment gets a new reminder for its new time.
        Assert.Equal(2, await CountAsync(business.TenantId, "Reminder", "Cancelled"));
        Assert.Equal(1, await CountAsync(business.TenantId, "Reminder", "Pending"));
        Assert.Equal(1, await CountAsync(business.TenantId, "Reschedule", "Sent"));
        Assert.Equal(1, await CountAsync(business.TenantId, "Cancellation", "Sent"));
        Assert.Equal(2, Sms.SentTo(e164).Count);

        // The new reminder is sent when due; the old ones never are.
        await MakeRemindersDueAsync(business.TenantId);
        await RunAsync(business.TenantId);
        Assert.Equal(3, Sms.SentTo(e164).Count);
        Assert.Equal(1, await CountAsync(business.TenantId, "Reminder", "Sent"));
    }

    [Fact]
    public async Task The_appointment_is_checked_again_immediately_before_sending()
    {
        var business = await BusinessAsync("Sms Recheck", 50, confirmations: false, cancellations: false);
        var (local, e164) = NewNumber();
        var customer = await CustomerAsync(business, "Alex Recheck", local);
        var booked = await BookAsync(business, customer, FromNow(TimeSpan.FromHours(3)));
        await RunAsync(business.TenantId);
        Assert.Equal(1, await CountAsync(business.TenantId, "Reminder", "Pending"));

        // Cancelled behind the scheduler's back (its event not yet taken): the due reminder is skipped, not sent.
        await Kit.ExecuteAsync(
            "UPDATE dbo.KB_Appointments SET StatusCode = 'Cancelled' WHERE TenantId = @p0 AND AppointmentId = @p1", business.TenantId, booked.AppointmentId);
        await MakeRemindersDueAsync(business.TenantId);
        await using (var scope = Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<NotificationDispatcher>().DispatchDueAsync(20, business.TenantId, Ct);
        }

        Assert.Empty(Sms.SentTo(e164));
        Assert.Equal("AppointmentNotActive", await Kit.ScalarAsync<string>(
            "SELECT Reason FROM dbo.KB_NotificationQueue WHERE TenantId = @p0 AND Kind = 'Reminder'", business.TenantId));
        Assert.Equal(new SmsBalance(50, 0, 0, 0), await BalanceAsync(business.TenantId));
    }

    // ------------------------------------------------------------------ Credits

    [Fact]
    public async Task Without_credits_nothing_is_sent_the_business_is_told_and_a_later_top_up_sends_nothing_stale()
    {
        var business = await BusinessAsync("Sms Empty Wallet", 0, reminders: false);
        var (local, e164) = NewNumber();
        var customer = await CustomerAsync(business, "Alex Broke", local);
        await BookAsync(business, customer, FromNow(TimeSpan.FromHours(3)));
        await BookAsync(business, customer, FromNow(TimeSpan.FromHours(4)));

        await RunAsync(business.TenantId);

        Assert.Empty(Sms.SentTo(e164));
        Assert.Equal(2, await CountAsync(business.TenantId, "Confirmation", "FailedInsufficientCredits"));
        Assert.Equal(new SmsBalance(0, 0, 0, 0), await BalanceAsync(business.TenantId));
        Assert.Equal(2, await Kit.ScalarAsync<int>(
            "SELECT COUNT(*) FROM dbo.KB_SmsMessages WHERE TenantId = @p0 AND StatusCode = 'Failed' AND ErrorCode = 'NoCredits'", business.TenantId));

        // One email to the owner (not one per message), sent through the queue.
        Assert.Equal(1, await CountAsync(business.TenantId, "SmsNotSent", "Sent"));
        var mailbox = Services.GetRequiredService<DevelopmentMailbox>();
        Assert.Single(mailbox.ListFor(business.World.Owner.Email), m => m.Message.Category == "Sms.SmsNotSent");

        // Credits arrive later: the failed messages stay failed (they would be stale), nothing is sent.
        await AdjustAsync(business.TenantId, 20, business.UserId);
        await RunAsync(business.TenantId);
        Assert.Empty(Sms.SentTo(e164));
        Assert.Equal(new SmsBalance(20, 0, 0, 0), await BalanceAsync(business.TenantId));
        await AssertReconciledAsync(business.TenantId);
    }

    [Fact]
    public async Task A_provider_outage_returns_the_credits_and_retries_and_a_refusal_is_never_charged()
    {
        var business = await BusinessAsync("Sms Outage", 10, reminders: false);
        var (local, e164) = NewNumber();
        var (badLocal, badE164) = NewNumber();
        var customer = await CustomerAsync(business, "Alex Outage", local);
        var invalid = await CustomerAsync(business, "Jo Invalid", badLocal);
        Sms.Next(e164, FakeSmsOutcome.Unavailable);
        Sms.Next(badE164, FakeSmsOutcome.RejectInvalidNumber);
        await BookAsync(business, customer, FromNow(TimeSpan.FromHours(3)));
        await BookAsync(business, invalid, FromNow(TimeSpan.FromHours(4)));

        await RunAsync(business.TenantId);

        Assert.Empty(Sms.SentTo(e164));
        Assert.Equal(1, await CountAsync(business.TenantId, "Confirmation", "Pending")); // waiting for its retry
        Assert.Equal(1, await CountAsync(business.TenantId, "Confirmation", "Failed"));
        Assert.Equal("ProviderRejected", await Kit.ScalarAsync<string>(
            "SELECT Reason FROM dbo.KB_NotificationQueue WHERE TenantId = @p0 AND StatusCode = 'Failed'", business.TenantId));
        Assert.Equal(new SmsBalance(10, 0, 0, 0), await BalanceAsync(business.TenantId));

        // The retry falls due and goes through; the message is charged once.
        await Kit.ExecuteAsync(
            "UPDATE dbo.KB_NotificationQueue SET NextAttemptUtc = DATEADD(SECOND, -1, SYSUTCDATETIME()) WHERE TenantId = @p0 AND StatusCode = 'Pending'", business.TenantId);
        await RunAsync(business.TenantId);
        Assert.Single(Sms.SentTo(e164));
        Assert.Equal(new SmsBalance(9, 0, 0, 1), await BalanceAsync(business.TenantId));
        Assert.Equal(1, await Kit.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.KB_SmsMessages WHERE TenantId = @p0 AND StatusCode = 'Submitted'", business.TenantId));
        await AssertReconciledAsync(business.TenantId);
    }

    [Fact]
    public async Task A_failed_delivery_the_provider_did_not_charge_is_refunded_and_an_undelivered_one_is_not()
    {
        var business = await BusinessAsync("Sms Failures", 10, reminders: false);
        var (local1, e164a) = NewNumber();
        var (local2, e164b) = NewNumber();
        await BookAsync(business, await CustomerAsync(business, "Alex Failed", local1), FromNow(TimeSpan.FromHours(3)));
        await BookAsync(business, await CustomerAsync(business, "Jo Undelivered", local2), FromNow(TimeSpan.FromHours(4)));
        await RunAsync(business.TenantId);
        Assert.Equal(new SmsBalance(8, 0, 0, 2), await BalanceAsync(business.TenantId));

        var failed = Assert.Single(Sms.SentTo(e164a));
        var undelivered = Assert.Single(Sms.SentTo(e164b));
        Assert.Equal(HttpStatusCode.OK, await CallbackAsync(failed.Id, "failed", errorCode: "30008"));
        Sms.Finish(undelivered.Id, "undelivered");
        Assert.Equal(HttpStatusCode.OK, await CallbackAsync(undelivered.Id, "undelivered", errorCode: "30003"));

        Assert.Equal(new SmsBalance(9, 0, 0, 1), await BalanceAsync(business.TenantId));
        Assert.Equal("30008", await Kit.ScalarAsync<string>(
            "SELECT ErrorCode FROM dbo.KB_SmsMessages WHERE TenantId = @p0 AND StatusCode = 'Failed'", business.TenantId));
        Assert.Equal(1, await Kit.ScalarAsync<int>(
            "SELECT COUNT(*) FROM dbo.KB_SmsMessages WHERE TenantId = @p0 AND StatusCode = 'Undelivered' AND SegmentsBilled = 1", business.TenantId));

        // A late "delivered" after "failed" does not move the message backwards or charge again.
        Assert.Equal(HttpStatusCode.OK, await CallbackAsync(failed.Id, "sent"));
        Assert.Equal(new SmsBalance(9, 0, 0, 1), await BalanceAsync(business.TenantId));
        await AssertReconciledAsync(business.TenantId);
    }

    [Fact]
    public async Task Messages_without_a_final_callback_are_settled_by_a_status_check()
    {
        var business = await BusinessAsync("Sms Status Check", 10, reminders: false);
        var (local, e164) = NewNumber();
        await BookAsync(business, await CustomerAsync(business, "Alex Quiet", local), FromNow(TimeSpan.FromHours(3)));
        await RunAsync(business.TenantId);
        var sent = Assert.Single(Sms.SentTo(e164));
        Sms.Finish(sent.Id, "delivered", billedSegments: 3);

        await using var scope = Services.CreateAsyncScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<NotificationDispatcher>();
        Assert.Equal(0, await dispatcher.CheckUnsettledAsync(50, business.TenantId, cancellationToken: Ct)); // too recent: a callback may still come
        await Kit.ExecuteAsync("UPDATE dbo.KB_SmsMessages SET SubmittedUtc = DATEADD(MINUTE, -11, SubmittedUtc) WHERE TenantId = @p0", business.TenantId);
        Assert.Equal(1, await dispatcher.CheckUnsettledAsync(50, business.TenantId, cancellationToken: Ct));
        Assert.Equal(0, await dispatcher.CheckUnsettledAsync(50, business.TenantId, cancellationToken: Ct));
        Assert.Equal(new SmsBalance(7, 0, 0, 3), await BalanceAsync(business.TenantId));
        await AssertReconciledAsync(business.TenantId);
    }

    [Fact]
    public async Task A_customer_who_replied_STOP_is_opted_out_and_not_charged()
    {
        var business = await BusinessAsync("Sms Stop", 10, reminders: false);
        var (local, e164) = NewNumber();
        var customer = await CustomerAsync(business, "Alex Stop", local);
        Sms.Next(e164, FakeSmsOutcome.RejectOptedOut);
        await BookAsync(business, customer, FromNow(TimeSpan.FromHours(3)));
        await RunAsync(business.TenantId);

        Assert.False(await Kit.ScalarAsync<bool>("SELECT SmsReminders FROM dbo.KB_Customers WHERE TenantId = @p0 AND CustomerId = @p1", business.TenantId, customer));
        Assert.Equal("OptedOut", await Kit.ScalarAsync<string>("SELECT Reason FROM dbo.KB_NotificationQueue WHERE TenantId = @p0", business.TenantId));
        Assert.Equal(new SmsBalance(10, 0, 0, 0), await BalanceAsync(business.TenantId));

        // Later bookings queue nothing for this customer.
        await BookAsync(business, customer, FromNow(TimeSpan.FromHours(6)));
        await RunAsync(business.TenantId);
        Assert.Equal(1, await Kit.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.KB_NotificationQueue WHERE TenantId = @p0", business.TenantId));
    }

    [Fact]
    public async Task Status_callbacks_must_be_signed_by_the_provider()
    {
        var business = await BusinessAsync("Sms Callback Auth", 10, reminders: false);
        var (local, e164) = NewNumber();
        await BookAsync(business, await CustomerAsync(business, "Alex Signed", local), FromNow(TimeSpan.FromHours(3)));
        await RunAsync(business.TenantId);
        var sent = Assert.Single(Sms.SentTo(e164));

        Assert.Equal(HttpStatusCode.BadRequest, await CallbackAsync(sent.Id, "failed", signature: "bm90IGEgc2lnbmF0dXJl"));
        Assert.Equal(HttpStatusCode.BadRequest, await CallbackAsync(sent.Id, "failed", account: "ACsomeoneelse000000000000000000000"));
        Assert.Equal(HttpStatusCode.OK, await CallbackAsync("SMunknown0000000000", "delivered")); // unknown: acknowledged, nothing changes

        using var http = sql.Web.CreateClient();
        using var other = await http.PostAsync(new Uri("/webhooks/sms/twilio", UriKind.Relative), new FormUrlEncodedContent([new("MessageSid", "SMx")]), Ct);
        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode); // not the provider in use

        Assert.Equal("Submitted", await Kit.ScalarAsync<string>("SELECT StatusCode FROM dbo.KB_SmsMessages WHERE TenantId = @p0", business.TenantId));
        Assert.Equal(new SmsBalance(9, 0, 0, 1), await BalanceAsync(business.TenantId));
    }

    // ------------------------------------------------------------------ Low balance

    [Fact]
    public async Task Low_balance_warnings_go_once_per_threshold_by_email_and_re_arm_after_a_top_up()
    {
        var business = await BusinessAsync("Sms Low Balance", 60, reminders: false, confirmations: false);
        var tenant = business.TenantId;
        await RunAsync(tenant);
        Assert.Equal(0, await Kit.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.KB_NotificationQueue WHERE TenantId = @p0", tenant));

        await AdjustAsync(tenant, -15, business.UserId); // 45: below 50
        await RunAsync(tenant);
        await RunAsync(tenant);
        Assert.Equal(1, await CountAsync(tenant, "LowBalance", "Sent"));

        await AdjustAsync(tenant, -30, business.UserId); // 15: below 20
        await RunAsync(tenant);
        Assert.Equal(2, await CountAsync(tenant, "LowBalance", "Sent"));

        await AdjustAsync(tenant, 100, business.UserId); // 115: every threshold re-armed
        await RunAsync(tenant);
        Assert.Equal(3, await Kit.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.KB_SmsBalanceNotifications WHERE TenantId = @p0 AND IsArmed = 1", tenant));
        await AdjustAsync(tenant, -110, business.UserId); // 5: below 50 and 20 at once, one email
        await RunAsync(tenant);
        Assert.Equal(3, await CountAsync(tenant, "LowBalance", "Sent"));

        var emails = Services.GetRequiredService<DevelopmentMailbox>().ListFor(business.World.Owner.Email).Where(m => m.Message.Category == "Sms.LowBalance").ToList();
        Assert.Equal(3, emails.Count);
        Assert.Contains("5", emails[0].Message.TextBody, StringComparison.Ordinal);
        Assert.Contains("/app/sms", emails[0].Message.TextBody, StringComparison.Ordinal);

        // No SMS credits were used for the warnings.
        Assert.Equal(new SmsBalance(5, 0, 0, 0), await BalanceAsync(tenant));

        // The thresholds are the business's own.
        await using var scope = Services.CreateAsyncScope();
        var settings = scope.ServiceProvider.GetRequiredService<SmsSettingsService>();
        await settings.SetThresholdsAsync(tenant, "100, 10", business.UserId, Ct);
        Assert.Equal([100, 10], (await settings.GetAsync(tenant, Ct)).Thresholds.Select(t => t.Threshold).OrderDescending());
        var bad = await Assert.ThrowsAsync<DomainValidationException>(() => settings.SetThresholdsAsync(tenant, "1,2,3,4,5,6", business.UserId, Ct));
        Assert.Equal("Sms.ThresholdsInvalid", bad.ReasonCode);
    }

    // ------------------------------------------------------------------ Automatic top-up

    private async Task<string> SaveCardAsync(SmsBusiness business)
    {
        await using (var scope = Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<SmsSettingsService>().StartCardSetupAsync(
                business.TenantId, "Sms Auto", business.World.Owner.Email, "GBP", new Uri("https://www.keybooker.com/app/sms/settings?card=saved"),
                new Uri("https://www.keybooker.com/app/sms/settings"), DateTime.UtcNow, Ct);
        }

        var session = Kit.Stripe.SetupSessionFor(business.TenantId);
        var method = Kit.Stripe.CompleteSetup(session);
        await Kit.DeliverAsync(StripeEndpoint.Platform, FakeStripe.Event("checkout.session.completed", "checkout.session", session));
        return method;
    }

    [Fact]
    public async Task Automatic_top_up_needs_a_saved_card_and_explicit_consent_and_is_off_by_default()
    {
        var business = await BusinessAsync("Sms Auto Consent", 0, reminders: false, confirmations: false);
        await using var scope = Services.CreateAsyncScope();
        var settings = scope.ServiceProvider.GetRequiredService<SmsSettingsService>();
        var initial = await settings.GetAsync(business.TenantId, Ct);
        Assert.False(initial.AutoTopUpEnabled);
        Assert.False(initial.HasPaymentMethod);

        var noCard = await Assert.ThrowsAsync<DomainValidationException>(() => settings.ConfigureAutoTopUpAsync(
            business.TenantId, new AutoTopUpUpdate(true, 20, "Sms100", 50m, 2, true), business.UserId, Ct));
        Assert.Equal("Sms.AutoTopUpNeedsCard", noCard.ReasonCode);

        await SaveCardAsync(business);
        var incomplete = await Assert.ThrowsAsync<DomainValidationException>(() => settings.ConfigureAutoTopUpAsync(
            business.TenantId, new AutoTopUpUpdate(true, 20, "Sms100", null, 2, true), business.UserId, Ct));
        Assert.Equal("Sms.AutoTopUpInvalid", incomplete.ReasonCode);
        var unsold = await Assert.ThrowsAsync<DomainValidationException>(() => settings.ConfigureAutoTopUpAsync(
            business.TenantId, new AutoTopUpUpdate(true, 20, "Sms2500", 500m, 2, true), business.UserId, Ct));
        Assert.Equal("Sms.PackageUnavailable", unsold.ReasonCode);

        await settings.ConfigureAutoTopUpAsync(business.TenantId, new AutoTopUpUpdate(true, 20, "Sms100", 50m, 2, true), business.UserId, Ct);
        var on = await settings.GetAsync(business.TenantId, Ct);
        Assert.True(on.AutoTopUpEnabled);
        Assert.True(on.HasPaymentMethod);
        Assert.NotNull(on.AutoTopUpConsentUtc);
        Assert.Equal(1, await Kit.ScalarAsync<int>(
            "SELECT COUNT(*) FROM dbo.KB_AuditLogs WHERE TenantId = @p0 AND Action = 'Sms.AutoTopUpEnabled'", business.TenantId));
        Assert.Equal(SmsSettingsService.AutoTopUpConsentVersion, await Kit.ScalarAsync<string>(
            "SELECT AutoTopUpConsentVersion FROM dbo.KB_SmsSettings WHERE TenantId = @p0", business.TenantId));

        // Switched off at any time.
        await settings.ConfigureAutoTopUpAsync(business.TenantId, new AutoTopUpUpdate(false, null, null, null, null, false), business.UserId, Ct);
        Assert.False((await settings.GetAsync(business.TenantId, Ct)).AutoTopUpEnabled);
    }

    [Fact]
    public async Task Automatic_top_up_charges_once_credits_only_after_Stripe_confirms_and_keeps_to_the_monthly_limits()
    {
        var business = await BusinessAsync("Sms Auto Top Up", 10, reminders: false, confirmations: false);
        var tenant = business.TenantId;
        var card = await SaveCardAsync(business);
        await using (var scope = Services.CreateAsyncScope())
        {
            // Sms100 costs more than half the limit: one top-up fits in the month, a second would not.
            var price = await Kit.ScalarAsync<decimal>(
                "SELECT x.Amount FROM dbo.KB_SmsCreditPackagePrices AS x JOIN dbo.KB_SmsCreditPackages AS p ON p.SmsCreditPackageId = x.SmsCreditPackageId WHERE p.Code = 'Sms100' AND x.CurrencyCode = 'GBP' AND x.IsActive = 1");
            await scope.ServiceProvider.GetRequiredService<SmsSettingsService>().ConfigureAutoTopUpAsync(
                tenant, new AutoTopUpUpdate(true, 20, "Sms100", price * 1.5m, 3, true), business.UserId, Ct);
        }

        await RunAsync(tenant);
        await RunAsync(tenant); // still processing at Stripe: no second charge
        var request = Assert.Single(Kit.Stripe.OffSessionRequests, r => r.TenantId == tenant);
        Assert.Equal(card, request.PaymentMethodId);
        Assert.Equal(new SmsBalance(10, 0, 0, 0), await BalanceAsync(tenant)); // never credited before confirmation

        var intent = await Kit.ScalarAsync<string>("SELECT StripePaymentIntentId FROM dbo.KB_SmsCreditPurchases WHERE TenantId = @p0 AND IsAutomatic = 1", tenant);
        Kit.Stripe.SettlePaymentIntent(intent!, "succeeded");
        await Kit.DeliverAsync(StripeEndpoint.Platform, FakeStripe.Event("payment_intent.succeeded", "payment_intent", intent!));
        await Kit.DeliverAsync(StripeEndpoint.Platform, FakeStripe.Event("payment_intent.succeeded", "payment_intent", intent!)); // a second delivery
        Assert.Equal(new SmsBalance(110, 0, 100, 0), await BalanceAsync(tenant));
        Assert.Equal(1, await Kit.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.KB_SmsCreditTransactions WHERE TenantId = @p0 AND Kind = 'AutoTopUp'", tenant));
        await RunAsync(tenant);
        Assert.Equal(1, await CountAsync(tenant, "AutoTopUpSucceeded", "Sent"));

        // Below the threshold again: the monthly spending limit stops a second top-up.
        await AdjustAsync(tenant, -100, business.UserId);
        await RunAsync(tenant);
        Assert.Single(Kit.Stripe.OffSessionRequests, r => r.TenantId == tenant);
        await AssertReconciledAsync(tenant);
    }

    [Fact]
    public async Task A_declined_automatic_top_up_adds_nothing_pauses_and_tells_the_owner()
    {
        var business = await BusinessAsync("Sms Auto Declined", 5, reminders: false, confirmations: false);
        var tenant = business.TenantId;
        await SaveCardAsync(business);
        await using (var scope = Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<SmsSettingsService>().ConfigureAutoTopUpAsync(
                tenant, new AutoTopUpUpdate(true, 20, "Sms50", 1000m, 5, false), business.UserId, Ct);
        }

        // The payment starts processing, then Stripe reports the card declined.
        await RunAsync(tenant);
        var intent = await Kit.ScalarAsync<string>("SELECT StripePaymentIntentId FROM dbo.KB_SmsCreditPurchases WHERE TenantId = @p0 AND IsAutomatic = 1", tenant);
        Kit.Stripe.SettlePaymentIntent(intent!, "requires_payment_method");
        await Kit.DeliverAsync(StripeEndpoint.Platform, FakeStripe.Event("payment_intent.payment_failed", "payment_intent", intent!));

        Assert.Equal(new SmsBalance(5, 0, 0, 0), await BalanceAsync(tenant));
        Assert.Equal("Expired", await Kit.ScalarAsync<string>("SELECT StatusCode FROM dbo.KB_SmsCreditPurchases WHERE TenantId = @p0 AND IsAutomatic = 1", tenant));
        Assert.NotNull(await Kit.ScalarAsync<string>("SELECT AutoTopUpPausedReason FROM dbo.KB_SmsSettings WHERE TenantId = @p0", tenant));
        await RunAsync(tenant);
        Assert.Equal(1, await CountAsync(tenant, "AutoTopUpFailed", "Sent"));
        Assert.Single(Kit.Stripe.OffSessionRequests, r => r.TenantId == tenant); // paused: no new attempt

        // A card that needs the cardholder present fails at once, the same way.
        var other = await BusinessAsync("Sms Auto Sca", 5, reminders: false, confirmations: false);
        await SaveCardAsync(other);
        await using (var scope = Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<SmsSettingsService>().ConfigureAutoTopUpAsync(
                other.TenantId, new AutoTopUpUpdate(true, 20, "Sms50", 1000m, 5, false), other.UserId, Ct);
        }

        Kit.Stripe.OffSessionOutcome = "requires_action";
        try
        {
            await using var scope = Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<SmsAutomationService>().StartAutoTopUpsAsync(other.TenantId, Ct);
        }
        finally
        {
            Kit.Stripe.OffSessionOutcome = "processing";
        }

        Assert.Equal("Expired", await Kit.ScalarAsync<string>("SELECT StatusCode FROM dbo.KB_SmsCreditPurchases WHERE TenantId = @p0 AND IsAutomatic = 1", other.TenantId));
        Assert.Equal(new SmsBalance(5, 0, 0, 0), await BalanceAsync(other.TenantId));
    }

    // ------------------------------------------------------------------ Tenancy

    [Fact]
    public async Task One_business_cannot_see_or_change_another_businesss_messages()
    {
        var mine = await BusinessAsync("Sms Tenant Mine", 10, reminders: false);
        var theirs = await BusinessAsync("Sms Tenant Theirs", 10, reminders: false);
        var (local, e164) = NewNumber();
        await BookAsync(theirs, await CustomerAsync(theirs, "Alex Theirs", local), FromNow(TimeSpan.FromHours(3)));

        await RunAsync(mine.TenantId);
        Assert.Empty(Sms.SentTo(e164)); // a pass for one business leaves the other's queue alone
        await RunAsync(theirs.TenantId);
        Assert.Single(Sms.SentTo(e164));

        var queueId = await Kit.ScalarAsync<long>("SELECT NotificationQueueId FROM dbo.KB_NotificationQueue WHERE TenantId = @p0", theirs.TenantId);
        await using var scope = Services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<INotificationRepository>();
        Assert.Null(await repository.GetSmsContextAsync(mine.TenantId, queueId, Ct));
        Assert.Empty(await repository.ListHistoryAsync(mine.TenantId, 50, Ct));
        Assert.Single(await repository.ListHistoryAsync(theirs.TenantId, 50, Ct));
        var settings = scope.ServiceProvider.GetRequiredService<SmsSettingsService>();
        var theirRule = (await settings.GetAsync(theirs.TenantId, Ct)).Rules[0].Id;
        await Assert.ThrowsAsync<NotFoundException>(() => settings.RemoveReminderAsync(mine.TenantId, theirRule, mine.UserId, Ct));
        Assert.Equal(2, (await settings.GetAsync(theirs.TenantId, Ct)).Rules.Count);
    }
}
