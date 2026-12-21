CREATE OR ALTER PROCEDURE dbo.KB_SP_AppointmentAttendee_Remove
    @TenantId               INT,
    @ActorUserId            BIGINT = NULL,
    @AppointmentAttendeeId  BIGINT
AS
/*  Purpose : Cancel one attendee's places. The row stays, with CancelledUtc set, for history.
    Tenancy : Tenant-scoped. Needs Appointments.Manage when there is an actor.
    Errors  : 50403; 50404.
    Result  : One row: AppointmentId, StartUtc, StatusCode and RowVersion of the appointment.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @ActorUserId IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Appointments.Manage'))
        THROW 50403, N'Not allowed.', 1;

    BEGIN TRAN;

    DECLARE @AppointmentId BIGINT;
    UPDATE dbo.KB_AppointmentAttendees SET CancelledUtc = SYSUTCDATETIME(), @AppointmentId = AppointmentId
     WHERE TenantId = @TenantId AND AppointmentAttendeeId = @AppointmentAttendeeId AND CancelledUtc IS NULL;
    IF @AppointmentId IS NULL
        THROW 50404, N'Attendee not found.', 1;

    UPDATE dbo.KB_Appointments SET ModifiedUtc = SYSUTCDATETIME(), ModifiedByUserId = @ActorUserId
     WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId;

    INSERT dbo.KB_OutboxEvents (TenantId, EventType, AggregateType, AggregateId, PayloadJson)
    VALUES (@TenantId, 'AttendeeCancelled', 'Appointment', @AppointmentId,
            (SELECT @AppointmentAttendeeId AS attendeeId FOR JSON PATH, WITHOUT_ARRAY_WRAPPER));

    COMMIT;

    SELECT AppointmentId, StartUtc, StatusCode, RowVersion FROM dbo.KB_Appointments WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId;
END
