CREATE OR ALTER PROCEDURE dbo.KB_SP_CustomerPackage_Return
    @TenantId               INT,
    @AppointmentId          BIGINT,
    @AppointmentAttendeeId  BIGINT = NULL
AS
/*  Purpose : Give back the package sessions used for an appointment's places (all attendees, or one), when the
              appointment is cancelled or an attendee is taken off. Locks the packages in id order.
    Tenancy : Tenant-scoped. Runs inside the cancelling transaction.
    Result  : One row: Returned (sessions given back).
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Used TABLE (AppointmentAttendeeId BIGINT PRIMARY KEY, CustomerPackageId BIGINT, Places SMALLINT);

    BEGIN TRAN;

    INSERT @Used (AppointmentAttendeeId, CustomerPackageId, Places)
    SELECT AppointmentAttendeeId, CustomerPackageId, Places
      FROM dbo.KB_AppointmentAttendees WITH (UPDLOCK)
     WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId AND CustomerPackageId IS NOT NULL
       AND (@AppointmentAttendeeId IS NULL OR AppointmentAttendeeId = @AppointmentAttendeeId);

    -- Lock in id order, as every other writer of KB_CustomerPackages does, to avoid deadlocks.
    DECLARE @Locked INT = (SELECT COUNT(*) FROM dbo.KB_CustomerPackages WITH (UPDLOCK, ROWLOCK)
                            WHERE TenantId = @TenantId AND CustomerPackageId IN (SELECT CustomerPackageId FROM @Used));

    UPDATE p SET SessionsUsed = p.SessionsUsed - u.Total
      FROM dbo.KB_CustomerPackages AS p
      JOIN (SELECT CustomerPackageId, SUM(Places) AS Total FROM @Used GROUP BY CustomerPackageId) AS u ON u.CustomerPackageId = p.CustomerPackageId
     WHERE p.TenantId = @TenantId;

    UPDATE a SET CustomerPackageId = NULL
      FROM dbo.KB_AppointmentAttendees AS a
      JOIN @Used AS u ON u.AppointmentAttendeeId = a.AppointmentAttendeeId
     WHERE a.TenantId = @TenantId;

    COMMIT;

    SELECT CAST(ISNULL(SUM(Places), 0) AS INT) AS Returned FROM @Used;
END
