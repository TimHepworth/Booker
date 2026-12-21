CREATE OR ALTER PROCEDURE dbo.KB_SP_CustomerPackage_Redeem
    @TenantId               INT,
    @ActorUserId            BIGINT = NULL,
    @AppointmentAttendeeId  BIGINT,
    @CustomerPackageId      BIGINT
AS
/*  Purpose : Pay for an attendee's places with sessions from one of their packages. Locks the package row, so
              concurrent bookings can never use more sessions than were bought (the balance check and the update are
              one step under the lock; a CHECK constraint backs it up).
    Tenancy : Tenant-scoped. Needs Appointments.Manage when there is an actor; no actor = public booking.
    Errors  : 50400 Packages.NotForCustomer / Packages.NotForService / Packages.Expired / Packages.AlreadyUsed /
              Packages.NoSessionsLeft / Booking.AppointmentClosed; 50403; 50404.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @ActorUserId IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Appointments.Manage'))
        THROW 50403, N'Not allowed.', 1;

    BEGIN TRAN;

    DECLARE @AttendeeCustomer BIGINT, @AppointmentId BIGINT, @Places SMALLINT, @Existing BIGINT, @Cancelled DATETIME2 (0);
    SELECT @AttendeeCustomer = CustomerId, @AppointmentId = AppointmentId, @Places = Places, @Existing = CustomerPackageId, @Cancelled = CancelledUtc
      FROM dbo.KB_AppointmentAttendees WITH (UPDLOCK, ROWLOCK)
     WHERE TenantId = @TenantId AND AppointmentAttendeeId = @AppointmentAttendeeId;
    IF @AttendeeCustomer IS NULL
        THROW 50404, N'Attendee not found.', 1;
    IF @Cancelled IS NOT NULL
        THROW 50400, N'Booking.AppointmentClosed', 1;
    IF @Existing IS NOT NULL
        THROW 50400, N'Packages.AlreadyUsed', 1;
    IF EXISTS (SELECT 1 FROM dbo.KB_Appointments AS a
                 JOIN dbo.KB_AppointmentStatuses AS s ON s.StatusCode = a.StatusCode
                WHERE a.TenantId = @TenantId AND a.AppointmentId = @AppointmentId AND s.IsCancellation = 1)
        THROW 50400, N'Booking.AppointmentClosed', 1;

    DECLARE @PackageCustomer BIGINT, @ServiceId INT, @Total SMALLINT, @Used SMALLINT, @Expires DATETIME2 (0), @PackageCancelled DATETIME2 (0);
    SELECT @PackageCustomer = CustomerId, @ServiceId = ServiceId, @Total = SessionsTotal, @Used = SessionsUsed, @Expires = ExpiresUtc,
           @PackageCancelled = CancelledUtc
      FROM dbo.KB_CustomerPackages WITH (UPDLOCK, ROWLOCK)
     WHERE TenantId = @TenantId AND CustomerPackageId = @CustomerPackageId;
    IF @PackageCustomer IS NULL
        THROW 50404, N'Package not found.', 1;
    IF @PackageCustomer <> @AttendeeCustomer
        THROW 50400, N'Packages.NotForCustomer', 1;
    IF NOT EXISTS (SELECT 1 FROM dbo.KB_AppointmentServices WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId AND ServiceId = @ServiceId)
        THROW 50400, N'Packages.NotForService', 1;
    IF @PackageCancelled IS NOT NULL OR (@Expires IS NOT NULL AND @Expires <= SYSUTCDATETIME())
        THROW 50400, N'Packages.Expired', 1;
    IF @Used + @Places > @Total
        THROW 50400, N'Packages.NoSessionsLeft', 1;

    UPDATE dbo.KB_CustomerPackages SET SessionsUsed = SessionsUsed + @Places
     WHERE TenantId = @TenantId AND CustomerPackageId = @CustomerPackageId;
    UPDATE dbo.KB_AppointmentAttendees SET CustomerPackageId = @CustomerPackageId
     WHERE TenantId = @TenantId AND AppointmentAttendeeId = @AppointmentAttendeeId;

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, CASE WHEN @ActorUserId IS NULL THEN 'System' ELSE 'User' END,
            'CustomerPackage.Redeem', 'Appointment', CAST(@AppointmentId AS VARCHAR (64)));

    COMMIT;
END
