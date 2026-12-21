CREATE OR ALTER PROCEDURE dbo.KB_SP_Notification_ScheduleFromOutbox
    @BatchSize     INT = 100,
    @OnlyTenantId  INT = NULL
AS
/*  Purpose : Turns booking events from the transactional outbox into SMS notifications (spec §27, SMS.md §5):
              a confirmation when a booking is made or a hold is confirmed, a cancellation message, a message when
              it moves. Reminders for an appointment that was cancelled, moved or left are cancelled (new ones are
              planned by KB_SP_Notification_PlanReminders). Only kinds the business has switched on, for customers
              who accept SMS and have a number, for appointments still to come. Each message is queued once per
              idempotency key. Events older than a day are passed over without messages. One scheduler at a time.
              @OnlyTenantId limits the pass to one business (tests, support); NULL means all.
    Tenancy : Platform job; every row keeps its TenantId.
    Result  : Processed (events taken).
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Now DATETIME2 (0) = SYSUTCDATETIME();
    DECLARE @Events TABLE (Seq INT IDENTITY (1, 1) PRIMARY KEY, OutboxEventId BIGINT NOT NULL, TenantId INT NOT NULL, EventType VARCHAR (50) NOT NULL,
                           AggregateType VARCHAR (30) NOT NULL, AggregateId BIGINT NOT NULL, PayloadJson NVARCHAR (MAX) NULL, CreatedUtc DATETIME2 (3) NOT NULL);

    BEGIN TRAN;
    DECLARE @Lock INT;
    EXEC @Lock = sys.sp_getapplock @Resource = N'KB_NotificationScheduler', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 0;
    IF @Lock < 0
    BEGIN
        ROLLBACK;
        SELECT 0 AS Processed;
        RETURN;
    END

    INSERT @Events (OutboxEventId, TenantId, EventType, AggregateType, AggregateId, PayloadJson, CreatedUtc)
    SELECT TOP (CASE WHEN @BatchSize BETWEEN 1 AND 1000 THEN @BatchSize ELSE 100 END)
           OutboxEventId, TenantId, EventType, AggregateType, AggregateId, PayloadJson, CreatedUtc
      FROM dbo.KB_OutboxEvents
     WHERE ProcessedUtc IS NULL AND (@OnlyTenantId IS NULL OR TenantId = @OnlyTenantId)
     ORDER BY OutboxEventId;

    DECLARE @i INT = 1, @n INT = (SELECT COUNT(*) FROM @Events);
    DECLARE @TenantId INT, @EventType VARCHAR (50), @AggregateType VARCHAR (30), @AppointmentId BIGINT, @Payload NVARCHAR (MAX), @Created DATETIME2 (3);
    DECLARE @Status VARCHAR (20), @Start DATETIME2 (0), @Kind VARCHAR (30), @Attendee BIGINT, @Enabled BIT, @Prefix VARCHAR (20);
    WHILE @i <= @n
    BEGIN
        SELECT @TenantId = TenantId, @EventType = EventType, @AggregateType = AggregateType, @AppointmentId = AggregateId, @Payload = PayloadJson,
               @Created = CreatedUtc
          FROM @Events WHERE Seq = @i;
        SELECT @Status = NULL, @Start = NULL, @Kind = NULL, @Attendee = NULL, @Enabled = 0;

        IF @AggregateType = 'Appointment' AND @Created >= DATEADD(DAY, -1, @Now)
        BEGIN
            SELECT @Status = StatusCode, @Start = StartUtc FROM dbo.KB_Appointments WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId;

            IF @EventType = 'AppointmentCreated' AND @Status IN ('Pending', 'Confirmed')
                SET @Kind = 'Confirmation';
            ELSE IF @EventType = 'AppointmentStatusChanged' AND JSON_VALUE(@Payload, '$.fromStatus') = 'Reserved' AND @Status IN ('Pending', 'Confirmed')
                SET @Kind = 'Confirmation';
            ELSE IF @EventType = 'AttendeeAdded' AND @Status IN ('Pending', 'Confirmed')
                SELECT @Kind = 'Confirmation', @Attendee = TRY_CAST(JSON_VALUE(@Payload, '$.attendeeId') AS BIGINT);
            ELSE IF @EventType = 'AppointmentCancelled'
                SET @Kind = 'Cancellation';
            ELSE IF @EventType = 'AttendeeCancelled' AND @Status IN ('Pending', 'Confirmed')
                SELECT @Kind = 'Cancellation', @Attendee = TRY_CAST(JSON_VALUE(@Payload, '$.attendeeId') AS BIGINT);
            ELSE IF @EventType = 'AppointmentRescheduled' AND @Status IN ('Pending', 'Confirmed')
                SET @Kind = 'Reschedule';

            -- Reminders that no longer match the appointment are withdrawn now, not only when they fall due.
            IF @EventType IN ('AppointmentCancelled', 'AppointmentRescheduled', 'AttendeeCancelled', 'AppointmentStatusChanged', 'AppointmentReservationExpired')
                UPDATE q SET StatusCode = 'Cancelled', Reason = 'AppointmentChanged', CompletedUtc = @Now
                  FROM dbo.KB_NotificationQueue AS q
                 WHERE q.TenantId = @TenantId AND q.AppointmentId = @AppointmentId AND q.Kind = 'Reminder' AND q.StatusCode = 'Pending'
                   AND (ISNULL(@Status, '') NOT IN ('Pending', 'Confirmed') OR q.AppointmentStartUtc <> @Start
                        OR NOT EXISTS (SELECT 1 FROM dbo.KB_AppointmentAttendees AS x WHERE x.TenantId = q.TenantId AND x.AppointmentId = q.AppointmentId
                                          AND x.CustomerId = q.CustomerId AND x.CancelledUtc IS NULL));

            SELECT @Enabled = CASE @Kind WHEN 'Confirmation' THEN ConfirmationsEnabled WHEN 'Cancellation' THEN CancellationsEnabled
                                         WHEN 'Reschedule' THEN ReschedulesEnabled ELSE 0 END,
                   @Prefix = CASE @Kind WHEN 'Confirmation' THEN 'sms:conf:' WHEN 'Cancellation' THEN 'sms:cancel:' ELSE 'sms:move:' END
              FROM dbo.KB_SmsSettings WHERE TenantId = @TenantId;

            IF @Kind IS NOT NULL AND @Enabled = 1 AND @Start > @Now
                INSERT dbo.KB_NotificationQueue (TenantId, Kind, Channel, AppointmentId, CustomerId, AppointmentStartUtc, ScheduledForUtc, StaleAfterUtc, IdempotencyKey)
                SELECT @TenantId, @Kind, 'Sms', @AppointmentId, k.CustomerId, @Start, @Now, @Start, k.IdempotencyKey
                  FROM (SELECT DISTINCT x.CustomerId,
                               CONCAT(@Prefix, @TenantId, ':', @AppointmentId, ':', x.CustomerId,
                                      CASE WHEN @Kind = 'Reschedule' THEN ':' + CONVERT (VARCHAR (16), @Start, 120) ELSE '' END) AS IdempotencyKey
                          FROM dbo.KB_AppointmentAttendees AS x
                          JOIN dbo.KB_Customers AS c ON c.TenantId = x.TenantId AND c.CustomerId = x.CustomerId
                         WHERE x.TenantId = @TenantId AND x.AppointmentId = @AppointmentId
                           AND (@Attendee IS NULL OR x.AppointmentAttendeeId = @Attendee)
                           AND (x.CancelledUtc IS NULL OR @Kind = 'Cancellation')
                           AND c.SmsReminders = 1 AND c.Phone IS NOT NULL AND c.IsArchived = 0) AS k
                 WHERE NOT EXISTS (SELECT 1 FROM dbo.KB_NotificationQueue AS q WHERE q.IdempotencyKey = k.IdempotencyKey);
        END

        UPDATE dbo.KB_OutboxEvents SET ProcessedUtc = @Now, Attempts = Attempts + 1 WHERE OutboxEventId = (SELECT OutboxEventId FROM @Events WHERE Seq = @i);
        SET @i += 1;
    END
    COMMIT;

    SELECT @n AS Processed;
END
