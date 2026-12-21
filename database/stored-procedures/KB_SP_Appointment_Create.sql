CREATE OR ALTER PROCEDURE dbo.KB_SP_Appointment_Create
    @TenantId           INT,
    @ActorUserId        BIGINT = NULL,
    @Source             VARCHAR (10),
    @LocationId         INT = NULL,
    @AddressId          BIGINT = NULL,
    @StartUtc           DATETIME2 (0),
    @EndUtc             DATETIME2 (0),
    @TimeZoneId         VARCHAR (64),
    @StatusCode         VARCHAR (20),
    @SubStatusCode      VARCHAR (50) = NULL,
    @HoldExpiresUtc     DATETIME2 (0) = NULL,
    @Capacity           SMALLINT,
    @PriceAmount        DECIMAL (19, 4) = NULL,
    @CurrencyCode       CHAR (3),
    @DepositAmount      DECIMAL (19, 4) = 0,
    @Title              NVARCHAR (200) = NULL,
    @InternalNotes      NVARCHAR (2000) = NULL,
    @Services           dbo.KB_TT_AppointmentService READONLY,
    @Staff              dbo.KB_TT_Allocation READONLY,
    @Resources          dbo.KB_TT_Allocation READONLY,
    @Attendees          dbo.KB_TT_Attendee READONLY,
    @AllowStaffOverlap  BIT = 0
AS
/*  Purpose : Create an appointment with its services, allocations and attendees, after the authoritative
              conflict check, in one transaction, with its status history, audit entry and outbox event
              (ARCHITECTURE §7.6). The booking service has already validated the business rules and chosen the
              staff and resources; this procedure enforces what the database must guarantee whatever the caller.
    Tenancy : Tenant-scoped. Every id must belong to @TenantId (50404 otherwise). A member needs
              Appointments.Manage; with no actor the source must be Public (a customer booking) or Recurrence
              (the next occurrence of a series, created by the horizon job; audited as System).
    Errors  : 50400 (reason code); 50403; 50404; 51001; 51002.
    Result  : One row: AppointmentId, PublicId, BookingReference, RowVersion.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Now DATETIME2 (0) = SYSUTCDATETIME();

    IF @ActorUserId IS NOT NULL
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Appointments.Manage'))
            THROW 50403, N'Not allowed.', 1;
    END
    ELSE IF @Source NOT IN ('Public', 'Recurrence')
        THROW 50403, N'Only public bookings have no member.', 1;

    -- Shape of the request.
    IF NOT EXISTS (SELECT 1 FROM @Services)
        THROW 50400, N'Booking.ServiceRequired', 1;
    IF NOT EXISTS (SELECT 1 FROM dbo.KB_AppointmentStatuses WHERE StatusCode = @StatusCode AND IsTerminal = 0 AND BlocksCapacity = 1)
        THROW 50400, N'Booking.StatusInvalid', 1;
    IF (@StatusCode = 'Reserved' AND (@HoldExpiresUtc IS NULL OR @HoldExpiresUtc <= @Now)) OR (@StatusCode <> 'Reserved' AND @HoldExpiresUtc IS NOT NULL)
        THROW 50400, N'Booking.HoldInvalid', 1;
    IF EXISTS (SELECT 1 FROM @Staff AS a WHERE NOT EXISTS (SELECT 1 FROM @Services AS s WHERE s.SequenceNo = a.SequenceNo))
       OR EXISTS (SELECT 1 FROM @Resources AS a WHERE NOT EXISTS (SELECT 1 FROM @Services AS s WHERE s.SequenceNo = a.SequenceNo))
        THROW 50400, N'Booking.AllocationInvalid', 1;
    IF EXISTS (SELECT 1 FROM @Staff WHERE BlockStartUtc > StartUtc OR StartUtc >= EndUtc OR EndUtc > BlockEndUtc OR Quantity <> 1)
       OR EXISTS (SELECT 1 FROM @Resources WHERE BlockStartUtc > StartUtc OR StartUtc >= EndUtc OR EndUtc > BlockEndUtc OR Quantity < 1)
        THROW 50400, N'Booking.AllocationInvalid', 1;
    IF (SELECT ISNULL(SUM(Places), 0) FROM @Attendees) > @Capacity
        THROW 51002, N'Appointment.Places', 1;

    -- Ownership of everything referenced.
    IF @LocationId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM dbo.KB_Locations WHERE TenantId = @TenantId AND LocationId = @LocationId AND IsActive = 1)
        THROW 50404, N'Location not found.', 1;
    IF @AddressId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM dbo.KB_Addresses WHERE TenantId = @TenantId AND AddressId = @AddressId)
        THROW 50404, N'Address not found.', 1;
    IF EXISTS (SELECT 1 FROM @Services AS s
                WHERE NOT EXISTS (SELECT 1 FROM dbo.KB_Services AS v WHERE v.TenantId = @TenantId AND v.ServiceId = s.ServiceId AND v.IsActive = 1))
        THROW 50404, N'Service not found.', 1;
    IF EXISTS (SELECT 1 FROM @Attendees AS a
                WHERE NOT EXISTS (SELECT 1 FROM dbo.KB_Customers AS c WHERE c.TenantId = @TenantId AND c.CustomerId = a.CustomerId AND c.ArchivedUtc IS NULL))
        THROW 50404, N'Customer not found.', 1;
    IF EXISTS (SELECT 1 FROM @Attendees AS a
                WHERE a.ServiceRecipientId IS NOT NULL
                  AND NOT EXISTS (SELECT 1 FROM dbo.KB_ServiceRecipients AS r
                                   WHERE r.TenantId = @TenantId AND r.ServiceRecipientId = a.ServiceRecipientId AND r.CustomerId = a.CustomerId))
        THROW 50404, N'Service recipient not found.', 1;

    -- A short reference people can read out; unique per business.
    DECLARE @Reference VARCHAR (10);
    WHILE 1 = 1
    BEGIN
        SELECT @Reference = STRING_AGG (SUBSTRING ('ABCDEFGHJKLMNPQRSTUVWXYZ23456789', 1 + ABS (CHECKSUM (NEWID ())) % 32, 1), '')
          FROM (VALUES (1), (2), (3), (4), (5), (6), (7), (8)) AS v (n);
        IF NOT EXISTS (SELECT 1 FROM dbo.KB_Appointments WHERE TenantId = @TenantId AND BookingReference = @Reference)
            BREAK;
    END

    BEGIN TRAN;

    EXEC dbo.KB_SP_Appointment_CheckConflicts @TenantId = @TenantId, @ExcludeAppointmentId = NULL, @Staff = @Staff,
         @Resources = @Resources, @AllowStaffOverlap = @AllowStaffOverlap, @Raise = 1;

    INSERT dbo.KB_Appointments
        (TenantId, BookingReference, LocationId, AddressId, StartUtc, EndUtc, TimeZoneId, StatusCode, SubStatusCode, Capacity,
         PriceAmount, CurrencyCode, DepositAmount, HoldExpiresUtc, Source, Title, InternalNotes, CreatedByUserId)
    VALUES
        (@TenantId, @Reference, @LocationId, @AddressId, @StartUtc, @EndUtc, @TimeZoneId, @StatusCode, @SubStatusCode, @Capacity,
         @PriceAmount, @CurrencyCode, @DepositAmount, @HoldExpiresUtc, @Source, @Title, @InternalNotes, @ActorUserId);

    DECLARE @AppointmentId BIGINT = SCOPE_IDENTITY ();

    INSERT dbo.KB_AppointmentServices
        (TenantId, AppointmentId, SequenceNo, ServiceId, ServiceName, StartOffsetMinutes, DurationMinutes, PreparationMinutes,
         CleanupMinutes, PricingMode, PriceAmount)
    SELECT @TenantId, @AppointmentId, s.SequenceNo, s.ServiceId, v.Name, s.StartOffsetMinutes, s.DurationMinutes, s.PreparationMinutes,
           s.CleanupMinutes, s.PricingMode, s.PriceAmount
      FROM @Services AS s
      JOIN dbo.KB_Services AS v ON v.TenantId = @TenantId AND v.ServiceId = s.ServiceId;

    INSERT dbo.KB_AppointmentStaff (TenantId, AppointmentId, StaffId, SequenceNo, StartUtc, EndUtc, BlockStartUtc, BlockEndUtc, IsActive, HoldExpiresUtc)
    SELECT @TenantId, @AppointmentId, OwnerId, SequenceNo, StartUtc, EndUtc, BlockStartUtc, BlockEndUtc, 1, @HoldExpiresUtc FROM @Staff;

    INSERT dbo.KB_AppointmentResources (TenantId, AppointmentId, ResourceId, SequenceNo, Quantity, StartUtc, EndUtc, BlockStartUtc, BlockEndUtc, IsActive, HoldExpiresUtc)
    SELECT @TenantId, @AppointmentId, OwnerId, SequenceNo, Quantity, StartUtc, EndUtc, BlockStartUtc, BlockEndUtc, 1, @HoldExpiresUtc FROM @Resources;

    INSERT dbo.KB_AppointmentAttendees (TenantId, AppointmentId, CustomerId, ServiceRecipientId, IsPrimary, Places)
    SELECT @TenantId, @AppointmentId, CustomerId, ServiceRecipientId, IsPrimary, Places FROM @Attendees ORDER BY RowNo;

    INSERT dbo.KB_AppointmentStatusHistory (TenantId, AppointmentId, FromStatusCode, ToStatusCode, SubStatusCode, ChangedByUserId)
    VALUES (@TenantId, @AppointmentId, NULL, @StatusCode, @SubStatusCode, @ActorUserId);

    INSERT dbo.KB_OutboxEvents (TenantId, EventType, AggregateType, AggregateId, PayloadJson)
    VALUES (@TenantId, 'AppointmentCreated', 'Appointment', @AppointmentId,
            (SELECT @StatusCode AS status, @StartUtc AS startUtc, @EndUtc AS endUtc, @Source AS source FOR JSON PATH, WITHOUT_ARRAY_WRAPPER));

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, CASE WHEN @ActorUserId IS NOT NULL THEN 'User' WHEN @Source = 'Recurrence' THEN 'System' ELSE 'Public' END, 'Appointment.Created', 'Appointment',
            CAST(@AppointmentId AS VARCHAR (64)));

    COMMIT;

    SELECT AppointmentId, PublicId, BookingReference, RowVersion
      FROM dbo.KB_Appointments WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId;
END
