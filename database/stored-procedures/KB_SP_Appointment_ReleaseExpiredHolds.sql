CREATE OR ALTER PROCEDURE dbo.KB_SP_Appointment_ReleaseExpiredHolds
    @BatchSize  INT = 100
AS
/*  Purpose : Background clean-up: cancels temporary reservations whose hold has expired (ARCHITECTURE §7.10).
              Expired holds already stop blocking capacity in the conflict check, so this only tidies the
              appointment status and tells the outbox. Runs for every business.
    Tenancy : System job across businesses; never called with a user's input.
    Result  : One row: Released (count).
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Now DATETIME2 (0) = SYSUTCDATETIME();
    DECLARE @Released TABLE (TenantId INT NOT NULL, AppointmentId BIGINT NOT NULL, PRIMARY KEY (TenantId, AppointmentId));

    BEGIN TRAN;

    UPDATE TOP (@BatchSize) a
       SET StatusCode = 'Cancelled', HoldExpiresUtc = NULL, ModifiedUtc = @Now
    OUTPUT inserted.TenantId, inserted.AppointmentId INTO @Released
      FROM dbo.KB_Appointments AS a WITH (UPDLOCK, READPAST)
     WHERE a.HoldExpiresUtc <= @Now AND a.StatusCode = 'Reserved';

    UPDATE s SET IsActive = 0, HoldExpiresUtc = NULL
      FROM dbo.KB_AppointmentStaff AS s JOIN @Released AS r ON r.TenantId = s.TenantId AND r.AppointmentId = s.AppointmentId;
    UPDATE s SET IsActive = 0, HoldExpiresUtc = NULL
      FROM dbo.KB_AppointmentResources AS s JOIN @Released AS r ON r.TenantId = s.TenantId AND r.AppointmentId = s.AppointmentId;

    INSERT dbo.KB_AppointmentStatusHistory (TenantId, AppointmentId, FromStatusCode, ToStatusCode, Reason)
    SELECT TenantId, AppointmentId, 'Reserved', 'Cancelled', N'HoldExpired' FROM @Released;

    INSERT dbo.KB_OutboxEvents (TenantId, EventType, AggregateType, AggregateId, PayloadJson)
    SELECT TenantId, 'AppointmentReservationExpired', 'Appointment', AppointmentId, NULL FROM @Released;

    COMMIT;

    SELECT COUNT(*) AS Released FROM @Released;
END
