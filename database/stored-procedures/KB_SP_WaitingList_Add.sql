CREATE OR ALTER PROCEDURE dbo.KB_SP_WaitingList_Add
    @TenantId             INT,
    @ActorUserId          BIGINT = NULL,
    @CustomerId           BIGINT,
    @AppointmentId        BIGINT = NULL,
    @ServiceId            INT = NULL,
    @Places               SMALLINT = 1,
    @PreferredFromUtc     DATETIME2 (0) = NULL,
    @PreferredToUtc       DATETIME2 (0) = NULL,
    @Notes                NVARCHAR (500) = NULL,
    @WaitingListEntryId   BIGINT OUTPUT
AS
/*  Purpose : Put a customer on the waiting list for places on a session (@AppointmentId) or for a service in a
              time window (@ServiceId). A session must be full for the places asked for; otherwise they can be
              booked straight away.
    Tenancy : Tenant-scoped. Every id must belong to @TenantId. Needs Appointments.Manage when there is an actor.
    Errors  : 50400 WaitingList.TargetInvalid / WaitingList.PlacesAvailable / WaitingList.SessionClosed; 50403;
              50404; 2601 when the customer already waits for the session.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @ActorUserId IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Appointments.Manage'))
        THROW 50403, N'Not allowed.', 1;
    IF (@AppointmentId IS NULL AND @ServiceId IS NULL) OR (@AppointmentId IS NOT NULL AND @ServiceId IS NOT NULL) OR @Places < 1
        THROW 50400, N'WaitingList.TargetInvalid', 1;
    IF NOT EXISTS (SELECT 1 FROM dbo.KB_Customers WHERE TenantId = @TenantId AND CustomerId = @CustomerId AND ArchivedUtc IS NULL)
        THROW 50404, N'Customer not found.', 1;
    IF @ServiceId IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM dbo.KB_Services WHERE TenantId = @TenantId AND ServiceId = @ServiceId AND IsActive = 1)
        THROW 50404, N'Service not found.', 1;

    BEGIN TRAN;

    IF @AppointmentId IS NOT NULL
    BEGIN
        DECLARE @StatusCode VARCHAR (20), @Capacity SMALLINT;
        SELECT @StatusCode = StatusCode, @Capacity = Capacity
          FROM dbo.KB_Appointments WITH (UPDLOCK, ROWLOCK)
         WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId;
        IF @StatusCode IS NULL
            THROW 50404, N'Appointment not found.', 1;
        IF EXISTS (SELECT 1 FROM dbo.KB_AppointmentStatuses WHERE StatusCode = @StatusCode AND IsTerminal = 1)
            THROW 50400, N'WaitingList.SessionClosed', 1;

        DECLARE @Taken INT = (SELECT ISNULL(SUM(Places), 0) FROM dbo.KB_AppointmentAttendees
                               WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId AND CancelledUtc IS NULL);
        IF @Taken + @Places <= @Capacity
            THROW 50400, N'WaitingList.PlacesAvailable', 1;
    END

    INSERT dbo.KB_WaitingListEntries (TenantId, AppointmentId, ServiceId, CustomerId, Places, PreferredFromUtc, PreferredToUtc, Notes, CreatedByUserId)
    VALUES (@TenantId, @AppointmentId, @ServiceId, @CustomerId, @Places, @PreferredFromUtc, @PreferredToUtc, @Notes, @ActorUserId);
    SET @WaitingListEntryId = SCOPE_IDENTITY ();

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, CASE WHEN @ActorUserId IS NULL THEN 'System' ELSE 'User' END,
            'WaitingList.Add', 'WaitingListEntry', CAST(@WaitingListEntryId AS VARCHAR (64)));

    COMMIT;
END
