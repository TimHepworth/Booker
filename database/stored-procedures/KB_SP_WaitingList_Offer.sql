CREATE OR ALTER PROCEDURE dbo.KB_SP_WaitingList_Offer
    @TenantId       INT,
    @AppointmentId  BIGINT,
    @OfferMinutes   INT,
    @OnlyEntryId    BIGINT = NULL
AS
/*  Purpose : Offer what an appointment has free to the customers waiting, in the order they joined:
              * an active session: its free places (capacity less places taken and places already on offer) to the
                entries waiting for that session, each as long as its places fit;
              * a cancelled appointment: its time to the first entry waiting for one of its services whose window
                covers it, unless that time is already on offer. Entries waiting for the cancelled session itself are
                closed (Removed).
              Offers expire after @OfferMinutes. An offer does not hold the places: accepting books them through the
              booking engine, which re-checks capacity. With @OnlyEntryId only that entry is considered (a manual
              offer). Each offer writes a WaitingListOffered outbox event for notifications.
    Tenancy : Tenant-scoped. Runs inside the cancelling transaction, or from the offer-expiry job.
    Errors  : 50404.
    Result  : The entries offered (WaitingListEntryId).
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Now DATETIME2 (0) = SYSUTCDATETIME();
    DECLARE @Expires DATETIME2 (0) = DATEADD (MINUTE, @OfferMinutes, @Now);
    DECLARE @Offered TABLE (WaitingListEntryId BIGINT PRIMARY KEY);

    BEGIN TRAN;

    DECLARE @StatusCode VARCHAR (20), @Capacity SMALLINT, @StartUtc DATETIME2 (0), @EndUtc DATETIME2 (0);
    SELECT @StatusCode = StatusCode, @Capacity = Capacity, @StartUtc = StartUtc, @EndUtc = EndUtc
      FROM dbo.KB_Appointments WITH (UPDLOCK, ROWLOCK)
     WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId;
    IF @StatusCode IS NULL
        THROW 50404, N'Appointment not found.', 1;

    DECLARE @Active BIT = (SELECT CASE WHEN BlocksCapacity = 1 AND IsTerminal = 0 THEN 1 ELSE 0 END
                             FROM dbo.KB_AppointmentStatuses WHERE StatusCode = @StatusCode);

    IF @Active = 1
    BEGIN
        DECLARE @Free INT = @Capacity
            - (SELECT ISNULL(SUM(Places), 0) FROM dbo.KB_AppointmentAttendees
                WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId AND CancelledUtc IS NULL)
            - (SELECT ISNULL(SUM(Places), 0) FROM dbo.KB_WaitingListEntries
                WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId AND Status = 'Offered' AND OfferExpiresUtc > @Now);

        DECLARE @EntryId BIGINT, @Places SMALLINT;
        DECLARE Waiting CURSOR LOCAL FAST_FORWARD FOR
            SELECT WaitingListEntryId, Places FROM dbo.KB_WaitingListEntries WITH (UPDLOCK)
             WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId AND Status = 'Waiting'
               AND (@OnlyEntryId IS NULL OR WaitingListEntryId = @OnlyEntryId)
             ORDER BY CreatedUtc, WaitingListEntryId;
        OPEN Waiting;
        FETCH NEXT FROM Waiting INTO @EntryId, @Places;
        WHILE @@FETCH_STATUS = 0 AND @Free > 0
        BEGIN
            IF @Places <= @Free
            BEGIN
                UPDATE dbo.KB_WaitingListEntries
                   SET Status = 'Offered', OfferedUtc = @Now, OfferExpiresUtc = @Expires, OfferedAppointmentId = @AppointmentId, OfferedStartUtc = @StartUtc
                 WHERE TenantId = @TenantId AND WaitingListEntryId = @EntryId;
                INSERT @Offered VALUES (@EntryId);
                SET @Free -= @Places;
            END
            FETCH NEXT FROM Waiting INTO @EntryId, @Places;
        END
        CLOSE Waiting;
        DEALLOCATE Waiting;
    END
    ELSE
    BEGIN
        UPDATE dbo.KB_WaitingListEntries SET Status = 'Removed', ClosedUtc = @Now
         WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId AND Status IN ('Waiting', 'Offered');

        IF NOT EXISTS (SELECT 1 FROM dbo.KB_WaitingListEntries
                        WHERE TenantId = @TenantId AND OfferedAppointmentId = @AppointmentId AND ServiceId IS NOT NULL
                          AND Status = 'Offered' AND OfferExpiresUtc > @Now)
        BEGIN
            INSERT @Offered (WaitingListEntryId)
            SELECT TOP (1) w.WaitingListEntryId
              FROM dbo.KB_WaitingListEntries AS w WITH (UPDLOCK)
             WHERE w.TenantId = @TenantId AND w.Status = 'Waiting' AND w.ServiceId IS NOT NULL
               AND (@OnlyEntryId IS NULL OR w.WaitingListEntryId = @OnlyEntryId)
               AND EXISTS (SELECT 1 FROM dbo.KB_AppointmentServices AS s
                            WHERE s.TenantId = @TenantId AND s.AppointmentId = @AppointmentId AND s.ServiceId = w.ServiceId)
               AND (w.PreferredFromUtc IS NULL OR w.PreferredFromUtc <= @StartUtc)
               AND (w.PreferredToUtc IS NULL OR w.PreferredToUtc >= @EndUtc)
               AND @StartUtc > @Now
             ORDER BY w.CreatedUtc, w.WaitingListEntryId;

            UPDATE w
               SET Status = 'Offered', OfferedUtc = @Now, OfferExpiresUtc = @Expires, OfferedAppointmentId = @AppointmentId, OfferedStartUtc = @StartUtc
              FROM dbo.KB_WaitingListEntries AS w
              JOIN @Offered AS o ON o.WaitingListEntryId = w.WaitingListEntryId
             WHERE w.TenantId = @TenantId;
        END
    END

    INSERT dbo.KB_OutboxEvents (TenantId, EventType, AggregateType, AggregateId, PayloadJson)
    SELECT @TenantId, 'WaitingListOffered', 'WaitingListEntry', o.WaitingListEntryId,
           (SELECT @AppointmentId AS appointmentId, @Expires AS offerExpiresUtc FOR JSON PATH, WITHOUT_ARRAY_WRAPPER)
      FROM @Offered AS o;

    COMMIT;

    SELECT WaitingListEntryId FROM @Offered ORDER BY WaitingListEntryId;
END
