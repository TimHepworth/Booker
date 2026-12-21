CREATE OR ALTER PROCEDURE dbo.KB_SP_AppointmentAttendee_Add
    @TenantId            INT,
    @ActorUserId         BIGINT = NULL,
    @AppointmentId       BIGINT,
    @CustomerId          BIGINT,
    @ServiceRecipientId  BIGINT = NULL,
    @Places              SMALLINT = 1
AS
/*  Purpose : Book places on an existing appointment (a class or other group session). Locks the appointment
              row, so concurrent requests for the last place cannot both succeed (ARCHITECTURE §7.4).
    Tenancy : Tenant-scoped. Needs Appointments.Manage when there is an actor; no actor = public booking.
    Errors  : 50400 Booking.AppointmentClosed / Booking.PlacesInvalid; 50403; 50404; 51002 'Appointment.Places'.
    Result  : One row: AppointmentAttendeeId, RowVersion.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @ActorUserId IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Appointments.Manage'))
        THROW 50403, N'Not allowed.', 1;
    IF @Places < 1
        THROW 50400, N'Booking.PlacesInvalid', 1;
    IF NOT EXISTS (SELECT 1 FROM dbo.KB_Customers WHERE TenantId = @TenantId AND CustomerId = @CustomerId AND ArchivedUtc IS NULL)
        THROW 50404, N'Customer not found.', 1;
    IF @ServiceRecipientId IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM dbo.KB_ServiceRecipients WHERE TenantId = @TenantId AND ServiceRecipientId = @ServiceRecipientId AND CustomerId = @CustomerId)
        THROW 50404, N'Service recipient not found.', 1;

    BEGIN TRAN;

    DECLARE @StatusCode VARCHAR (20), @Capacity SMALLINT;
    SELECT @StatusCode = StatusCode, @Capacity = Capacity
      FROM dbo.KB_Appointments WITH (UPDLOCK, ROWLOCK)
     WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId;

    IF @StatusCode IS NULL
        THROW 50404, N'Appointment not found.', 1;
    IF EXISTS (SELECT 1 FROM dbo.KB_AppointmentStatuses WHERE StatusCode = @StatusCode AND IsTerminal = 1)
        THROW 50400, N'Booking.AppointmentClosed', 1;

    DECLARE @Taken INT = (SELECT ISNULL(SUM(Places), 0) FROM dbo.KB_AppointmentAttendees
                           WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId AND CancelledUtc IS NULL);
    IF @Taken + @Places > @Capacity
        THROW 51002, N'Appointment.Places', 1;

    INSERT dbo.KB_AppointmentAttendees (TenantId, AppointmentId, CustomerId, ServiceRecipientId, IsPrimary, Places)
    VALUES (@TenantId, @AppointmentId, @CustomerId, @ServiceRecipientId, CASE WHEN @Taken = 0 THEN 1 ELSE 0 END, @Places);
    DECLARE @AttendeeId BIGINT = SCOPE_IDENTITY ();

    UPDATE dbo.KB_Appointments SET ModifiedUtc = SYSUTCDATETIME(), ModifiedByUserId = @ActorUserId
     WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId;

    INSERT dbo.KB_OutboxEvents (TenantId, EventType, AggregateType, AggregateId, PayloadJson)
    VALUES (@TenantId, 'AttendeeAdded', 'Appointment', @AppointmentId,
            (SELECT @AttendeeId AS attendeeId, @CustomerId AS customerId, @Places AS places FOR JSON PATH, WITHOUT_ARRAY_WRAPPER));

    COMMIT;

    SELECT @AttendeeId AS AppointmentAttendeeId, RowVersion FROM dbo.KB_Appointments WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId;
END
