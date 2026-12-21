CREATE OR ALTER PROCEDURE dbo.KB_SP_Appointment_Update
    @TenantId            INT,
    @ActorUserId         BIGINT = NULL,
    @AppointmentId       BIGINT,
    @ExpectedRowVersion  BINARY (8),
    @LocationId          INT = NULL,
    @AddressId           BIGINT = NULL,
    @StartUtc            DATETIME2 (0),
    @EndUtc              DATETIME2 (0),
    @TimeZoneId          VARCHAR (64),
    @Capacity            SMALLINT,
    @PriceAmount         DECIMAL (19, 4) = NULL,
    @DepositAmount       DECIMAL (19, 4) = 0,
    @Title               NVARCHAR (200) = NULL,
    @InternalNotes       NVARCHAR (2000) = NULL,
    @Services            dbo.KB_TT_AppointmentService READONLY,
    @Staff               dbo.KB_TT_Allocation READONLY,
    @Resources           dbo.KB_TT_Allocation READONLY,
    @Attendees           dbo.KB_TT_Attendee READONLY,
    @ReplaceAttendees    BIT = 1,
    @AllowStaffOverlap   BIT = 0
AS
/*  Purpose : Change, move or resize an appointment: replaces its time, services and allocations (and its
              attendees when @ReplaceAttendees = 1) after the same authoritative conflict check as a new booking,
              ignoring the appointment's own allocations. A stale @ExpectedRowVersion fails cleanly (50409), so the
              diary can put the appointment back where it was. The status does not change.
    Tenancy : Tenant-scoped. Every id must belong to @TenantId. Needs Appointments.Manage (or no actor for a
              public change, such as a customer moving their own booking).
    Errors  : 50400 Booking.AppointmentClosed and other reason codes; 50403; 50404; 50409; 51001; 51002.
    Result  : One row: RowVersion.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @ActorUserId IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Appointments.Manage'))
        THROW 50403, N'Not allowed.', 1;

    IF NOT EXISTS (SELECT 1 FROM @Services)
        THROW 50400, N'Booking.ServiceRequired', 1;
    IF EXISTS (SELECT 1 FROM @Staff AS a WHERE NOT EXISTS (SELECT 1 FROM @Services AS s WHERE s.SequenceNo = a.SequenceNo))
       OR EXISTS (SELECT 1 FROM @Resources AS a WHERE NOT EXISTS (SELECT 1 FROM @Services AS s WHERE s.SequenceNo = a.SequenceNo))
       OR EXISTS (SELECT 1 FROM @Staff WHERE BlockStartUtc > StartUtc OR StartUtc >= EndUtc OR EndUtc > BlockEndUtc OR Quantity <> 1)
       OR EXISTS (SELECT 1 FROM @Resources WHERE BlockStartUtc > StartUtc OR StartUtc >= EndUtc OR EndUtc > BlockEndUtc OR Quantity < 1)
        THROW 50400, N'Booking.AllocationInvalid', 1;
    IF @LocationId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM dbo.KB_Locations WHERE TenantId = @TenantId AND LocationId = @LocationId AND IsActive = 1)
        THROW 50404, N'Location not found.', 1;
    IF @AddressId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM dbo.KB_Addresses WHERE TenantId = @TenantId AND AddressId = @AddressId)
        THROW 50404, N'Address not found.', 1;
    IF EXISTS (SELECT 1 FROM @Services AS s
                WHERE NOT EXISTS (SELECT 1 FROM dbo.KB_Services AS v WHERE v.TenantId = @TenantId AND v.ServiceId = s.ServiceId))
        THROW 50404, N'Service not found.', 1;
    IF @ReplaceAttendees = 1 AND EXISTS (SELECT 1 FROM @Attendees AS a
                WHERE NOT EXISTS (SELECT 1 FROM dbo.KB_Customers AS c WHERE c.TenantId = @TenantId AND c.CustomerId = a.CustomerId))
        THROW 50404, N'Customer not found.', 1;
    IF @ReplaceAttendees = 1 AND EXISTS (SELECT 1 FROM @Attendees AS a
                WHERE a.ServiceRecipientId IS NOT NULL
                  AND NOT EXISTS (SELECT 1 FROM dbo.KB_ServiceRecipients AS r
                                   WHERE r.TenantId = @TenantId AND r.ServiceRecipientId = a.ServiceRecipientId AND r.CustomerId = a.CustomerId))
        THROW 50404, N'Service recipient not found.', 1;

    BEGIN TRAN;

    DECLARE @StatusCode VARCHAR (20), @RowVersion BINARY (8), @OldStart DATETIME2 (0), @OldEnd DATETIME2 (0), @HoldExpiresUtc DATETIME2 (0);
    SELECT @StatusCode = StatusCode, @RowVersion = RowVersion, @OldStart = StartUtc, @OldEnd = EndUtc, @HoldExpiresUtc = HoldExpiresUtc
      FROM dbo.KB_Appointments WITH (UPDLOCK, ROWLOCK)
     WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId;

    IF @StatusCode IS NULL
        THROW 50404, N'Appointment not found.', 1;
    IF @RowVersion <> @ExpectedRowVersion
        THROW 50409, N'Appointment was changed by someone else.', 1;

    DECLARE @Blocks BIT, @Terminal BIT;
    SELECT @Blocks = BlocksCapacity, @Terminal = IsTerminal FROM dbo.KB_AppointmentStatuses WHERE StatusCode = @StatusCode;
    IF @Terminal = 1
        THROW 50400, N'Booking.AppointmentClosed', 1;

    DECLARE @Places INT = CASE WHEN @ReplaceAttendees = 1 THEN (SELECT ISNULL(SUM(Places), 0) FROM @Attendees)
                               ELSE (SELECT ISNULL(SUM(Places), 0) FROM dbo.KB_AppointmentAttendees
                                      WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId AND CancelledUtc IS NULL) END;
    IF @Places > @Capacity
        THROW 51002, N'Appointment.Places', 1;

    IF @Blocks = 1
        EXEC dbo.KB_SP_Appointment_CheckConflicts @TenantId = @TenantId, @ExcludeAppointmentId = @AppointmentId, @Staff = @Staff,
             @Resources = @Resources, @AllowStaffOverlap = @AllowStaffOverlap, @Raise = 1;

    UPDATE dbo.KB_Appointments
       SET LocationId = @LocationId, AddressId = @AddressId, StartUtc = @StartUtc, EndUtc = @EndUtc, TimeZoneId = @TimeZoneId,
           Capacity = @Capacity, PriceAmount = @PriceAmount, DepositAmount = @DepositAmount, Title = @Title, InternalNotes = @InternalNotes,
           ModifiedUtc = SYSUTCDATETIME(), ModifiedByUserId = @ActorUserId
     WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId;

    DELETE dbo.KB_AppointmentStaff WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId;
    DELETE dbo.KB_AppointmentResources WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId;
    DELETE dbo.KB_AppointmentServices WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId;

    INSERT dbo.KB_AppointmentServices
        (TenantId, AppointmentId, SequenceNo, ServiceId, ServiceName, StartOffsetMinutes, DurationMinutes, PreparationMinutes,
         CleanupMinutes, PricingMode, PriceAmount)
    SELECT @TenantId, @AppointmentId, s.SequenceNo, s.ServiceId, v.Name, s.StartOffsetMinutes, s.DurationMinutes, s.PreparationMinutes,
           s.CleanupMinutes, s.PricingMode, s.PriceAmount
      FROM @Services AS s
      JOIN dbo.KB_Services AS v ON v.TenantId = @TenantId AND v.ServiceId = s.ServiceId;

    INSERT dbo.KB_AppointmentStaff (TenantId, AppointmentId, StaffId, SequenceNo, StartUtc, EndUtc, BlockStartUtc, BlockEndUtc, IsActive, HoldExpiresUtc)
    SELECT @TenantId, @AppointmentId, OwnerId, SequenceNo, StartUtc, EndUtc, BlockStartUtc, BlockEndUtc, @Blocks, @HoldExpiresUtc FROM @Staff;

    INSERT dbo.KB_AppointmentResources (TenantId, AppointmentId, ResourceId, SequenceNo, Quantity, StartUtc, EndUtc, BlockStartUtc, BlockEndUtc, IsActive, HoldExpiresUtc)
    SELECT @TenantId, @AppointmentId, OwnerId, SequenceNo, Quantity, StartUtc, EndUtc, BlockStartUtc, BlockEndUtc, @Blocks, @HoldExpiresUtc FROM @Resources;

    IF @ReplaceAttendees = 1
    BEGIN
        DELETE dbo.KB_AppointmentAttendees WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId;
        INSERT dbo.KB_AppointmentAttendees (TenantId, AppointmentId, CustomerId, ServiceRecipientId, IsPrimary, Places)
        SELECT @TenantId, @AppointmentId, CustomerId, ServiceRecipientId, IsPrimary, Places FROM @Attendees ORDER BY RowNo;
    END

    DECLARE @EventType VARCHAR (50) = CASE WHEN @OldStart <> @StartUtc OR @OldEnd <> @EndUtc THEN 'AppointmentRescheduled' ELSE 'AppointmentUpdated' END;
    INSERT dbo.KB_OutboxEvents (TenantId, EventType, AggregateType, AggregateId, PayloadJson)
    VALUES (@TenantId, @EventType, 'Appointment', @AppointmentId,
            (SELECT @OldStart AS previousStartUtc, @StartUtc AS startUtc, @EndUtc AS endUtc FOR JSON PATH, WITHOUT_ARRAY_WRAPPER));

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, CASE WHEN @ActorUserId IS NULL THEN 'Public' ELSE 'User' END,
            CASE WHEN @EventType = 'AppointmentRescheduled' THEN 'Appointment.Rescheduled' ELSE 'Appointment.Updated' END,
            'Appointment', CAST(@AppointmentId AS VARCHAR (64)));

    COMMIT;

    SELECT RowVersion FROM dbo.KB_Appointments WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId;
END
