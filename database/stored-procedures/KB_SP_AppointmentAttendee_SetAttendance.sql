CREATE OR ALTER PROCEDURE dbo.KB_SP_AppointmentAttendee_SetAttendance
    @TenantId               INT,
    @ActorUserId            BIGINT = NULL,
    @AppointmentAttendeeId  BIGINT,
    @AttendanceStatus       VARCHAR (10) = NULL
AS
/*  Purpose : Record (or clear) whether an attendee came. The allowed values come from the business's configuration
              and are checked by the application; the column only takes the known values.
    Tenancy : Tenant-scoped. Needs Appointments.Manage when there is an actor.
    Errors  : 50400 Attendance.StatusInvalid / Attendance.PlaceCancelled; 50403; 50404.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @ActorUserId IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Appointments.Manage'))
        THROW 50403, N'Not allowed.', 1;
    IF @AttendanceStatus IS NOT NULL AND @AttendanceStatus NOT IN ('Attended', 'Absent', 'Late', 'Excused')
        THROW 50400, N'Attendance.StatusInvalid', 1;

    DECLARE @Cancelled DATETIME2 (0), @AppointmentId BIGINT;
    SELECT @Cancelled = CancelledUtc, @AppointmentId = AppointmentId
      FROM dbo.KB_AppointmentAttendees WHERE TenantId = @TenantId AND AppointmentAttendeeId = @AppointmentAttendeeId;
    IF @AppointmentId IS NULL
        THROW 50404, N'Attendee not found.', 1;
    IF @Cancelled IS NOT NULL
        THROW 50400, N'Attendance.PlaceCancelled', 1;

    UPDATE dbo.KB_AppointmentAttendees SET AttendanceStatus = @AttendanceStatus
     WHERE TenantId = @TenantId AND AppointmentAttendeeId = @AppointmentAttendeeId;

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, CASE WHEN @ActorUserId IS NULL THEN 'System' ELSE 'User' END,
            'Attendance.' + ISNULL(@AttendanceStatus, 'Cleared'), 'Appointment', CAST(@AppointmentId AS VARCHAR (64)));
END
