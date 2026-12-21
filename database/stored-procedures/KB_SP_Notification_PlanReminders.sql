CREATE OR ALTER PROCEDURE dbo.KB_SP_Notification_PlanReminders
    @HorizonMinutes  INT = 2880,
    @OnlyTenantId    INT = NULL
AS
/*  Purpose : Plans SMS reminders (spec §27) for every business that has them switched on: one per active lead time,
              per customer on a Pending or Confirmed appointment who accepts SMS and has a number, due within the
              horizon. A reminder is never planned once it would be stale (less than half its lead time left), so
              late bookings and changed rules never send stale reminders. Re-running is harmless: each reminder has
              one idempotency key per appointment start time, so a moved appointment gets new ones and the old ones
              are skipped. One planner at a time.
              @OnlyTenantId limits the pass to one business (tests, support); NULL means all.
    Tenancy : Platform job; every row keeps its TenantId.
    Result  : Planned.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Now DATETIME2 (0) = SYSUTCDATETIME();
    IF @HorizonMinutes IS NULL OR @HorizonMinutes NOT BETWEEN 5 AND 20160
        SET @HorizonMinutes = 2880;

    BEGIN TRAN;
    DECLARE @Lock INT;
    EXEC @Lock = sys.sp_getapplock @Resource = N'KB_ReminderPlanner', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 0;
    IF @Lock < 0
    BEGIN
        ROLLBACK;
        SELECT 0 AS Planned;
        RETURN;
    END

    INSERT dbo.KB_NotificationQueue (TenantId, Kind, Channel, AppointmentId, CustomerId, SmsReminderRuleId, AppointmentStartUtc, ScheduledForUtc,
                                     StaleAfterUtc, IdempotencyKey)
    SELECT p.TenantId, 'Reminder', 'Sms', p.AppointmentId, p.CustomerId, p.SmsReminderRuleId, p.StartUtc, p.DueUtc, p.StaleUtc, p.IdempotencyKey
      FROM (SELECT DISTINCT a.TenantId, a.AppointmentId, x.CustomerId, r.SmsReminderRuleId, a.StartUtc,
                   DATEADD(MINUTE, -r.LeadMinutes, a.StartUtc) AS DueUtc,
                   DATEADD(MINUTE, -(r.LeadMinutes / 2), a.StartUtc) AS StaleUtc,
                   CONCAT('sms:rem:', a.TenantId, ':', a.AppointmentId, ':', r.SmsReminderRuleId, ':', x.CustomerId, ':',
                          CONVERT (VARCHAR (16), a.StartUtc, 120)) AS IdempotencyKey
              FROM dbo.KB_SmsSettings AS s
              JOIN dbo.KB_SmsReminderRules AS r ON r.TenantId = s.TenantId AND r.IsActive = 1
              JOIN dbo.KB_Appointments AS a
                ON a.TenantId = s.TenantId AND a.StatusCode IN ('Pending', 'Confirmed')
               AND a.StartUtc > @Now AND a.StartUtc <= DATEADD(MINUTE, r.LeadMinutes + @HorizonMinutes, @Now)
              JOIN dbo.KB_AppointmentAttendees AS x ON x.TenantId = a.TenantId AND x.AppointmentId = a.AppointmentId AND x.CancelledUtc IS NULL
              JOIN dbo.KB_Customers AS c
                ON c.TenantId = x.TenantId AND c.CustomerId = x.CustomerId AND c.SmsReminders = 1 AND c.Phone IS NOT NULL AND c.IsArchived = 0
             WHERE s.RemindersEnabled = 1 AND (@OnlyTenantId IS NULL OR s.TenantId = @OnlyTenantId)
               AND DATEADD(MINUTE, -(r.LeadMinutes / 2), a.StartUtc) > @Now) AS p
     WHERE NOT EXISTS (SELECT 1 FROM dbo.KB_NotificationQueue AS q WHERE q.IdempotencyKey = p.IdempotencyKey);
    DECLARE @Planned INT = @@ROWCOUNT;
    COMMIT;

    SELECT @Planned AS Planned;
END
