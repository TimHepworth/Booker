CREATE OR ALTER PROCEDURE dbo.KB_SP_Appointment_ChangeStatus
    @TenantId            INT,
    @ActorUserId         BIGINT = NULL,
    @AppointmentId       BIGINT,
    @ExpectedRowVersion  BINARY (8) = NULL,
    @ToStatusCode        VARCHAR (20),
    @SubStatusCode       VARCHAR (50) = NULL,
    @Reason              NVARCHAR (500) = NULL
AS
/*  Purpose : Move an appointment to another status (or another sub-status of the same status) when the
              transition is allowed (KB_AppointmentStatusTransitions). Allocations follow the new status's
              BlocksCapacity flag, so a cancellation frees the staff and resources at once. Confirming a temporary
              reservation whose hold has expired re-checks its allocations first and fails with 51004 if they have
              been taken in the meantime. Covers confirm, release and cancel (ARCHITECTURE §7.10).
    Tenancy : Tenant-scoped. Needs Appointments.Manage when there is an actor; no actor = the public booking flow
              or a payment webhook.
    Errors  : 50403; 50404; 50409 (when @ExpectedRowVersion is given); 51003 '<from>.<to>'; 51004.
    Result  : One row: RowVersion.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Now DATETIME2 (0) = SYSUTCDATETIME();

    IF @ActorUserId IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Appointments.Manage'))
        THROW 50403, N'Not allowed.', 1;

    BEGIN TRAN;

    DECLARE @FromStatus VARCHAR (20), @FromSubStatus VARCHAR (50), @RowVersion BINARY (8), @HoldExpiresUtc DATETIME2 (0);
    SELECT @FromStatus = StatusCode, @FromSubStatus = SubStatusCode, @RowVersion = RowVersion, @HoldExpiresUtc = HoldExpiresUtc
      FROM dbo.KB_Appointments WITH (UPDLOCK, ROWLOCK)
     WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId;

    IF @FromStatus IS NULL
        THROW 50404, N'Appointment not found.', 1;
    IF @ExpectedRowVersion IS NOT NULL AND @RowVersion <> @ExpectedRowVersion
        THROW 50409, N'Appointment was changed by someone else.', 1;

    DECLARE @Message NVARCHAR (100) = @FromStatus + N'.' + @ToStatusCode;
    IF @FromStatus = @ToStatusCode
    BEGIN
        IF EXISTS (SELECT 1 FROM dbo.KB_AppointmentStatuses WHERE StatusCode = @FromStatus AND IsTerminal = 1)
           OR ISNULL(@FromSubStatus, '') = ISNULL(@SubStatusCode, '')
            THROW 51003, @Message, 1;
    END
    ELSE IF NOT EXISTS (SELECT 1 FROM dbo.KB_AppointmentStatusTransitions WHERE FromStatusCode = @FromStatus AND ToStatusCode = @ToStatusCode)
        THROW 51003, @Message, 1;

    DECLARE @Blocks BIT = (SELECT BlocksCapacity FROM dbo.KB_AppointmentStatuses WHERE StatusCode = @ToStatusCode);
    DECLARE @IsCancellation BIT = (SELECT IsCancellation FROM dbo.KB_AppointmentStatuses WHERE StatusCode = @ToStatusCode);

    -- A reservation whose hold ran out stopped blocking capacity at that moment; someone else may have booked since.
    IF @FromStatus = 'Reserved' AND @Blocks = 1 AND @HoldExpiresUtc <= @Now
    BEGIN
        DECLARE @Staff dbo.KB_TT_Allocation, @Resources dbo.KB_TT_Allocation;
        INSERT @Staff (RowNo, OwnerId, SequenceNo, Quantity, StartUtc, EndUtc, BlockStartUtc, BlockEndUtc)
        SELECT ROW_NUMBER() OVER (ORDER BY AppointmentStaffId), StaffId, SequenceNo, 1, StartUtc, EndUtc, BlockStartUtc, BlockEndUtc
          FROM dbo.KB_AppointmentStaff WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId;
        INSERT @Resources (RowNo, OwnerId, SequenceNo, Quantity, StartUtc, EndUtc, BlockStartUtc, BlockEndUtc)
        SELECT ROW_NUMBER() OVER (ORDER BY AppointmentResourceId), ResourceId, SequenceNo, Quantity, StartUtc, EndUtc, BlockStartUtc, BlockEndUtc
          FROM dbo.KB_AppointmentResources WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId;

        DECLARE @Conflicts TABLE (OwnerKind VARCHAR (10), OwnerId INT, ErrorNumber INT);
        INSERT @Conflicts
        EXEC dbo.KB_SP_Appointment_CheckConflicts @TenantId = @TenantId, @ExcludeAppointmentId = @AppointmentId,
             @Staff = @Staff, @Resources = @Resources, @AllowStaffOverlap = 0, @Raise = 0;
        IF EXISTS (SELECT 1 FROM @Conflicts)
            THROW 51004, N'Booking.ReservationExpired', 1;
    END

    UPDATE dbo.KB_Appointments
       SET StatusCode = @ToStatusCode, SubStatusCode = @SubStatusCode,
           HoldExpiresUtc = CASE WHEN @ToStatusCode = 'Reserved' THEN HoldExpiresUtc ELSE NULL END,
           ModifiedUtc = @Now, ModifiedByUserId = @ActorUserId
     WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId;

    UPDATE dbo.KB_AppointmentStaff
       SET IsActive = @Blocks, HoldExpiresUtc = CASE WHEN @ToStatusCode = 'Reserved' THEN HoldExpiresUtc ELSE NULL END
     WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId;
    UPDATE dbo.KB_AppointmentResources
       SET IsActive = @Blocks, HoldExpiresUtc = CASE WHEN @ToStatusCode = 'Reserved' THEN HoldExpiresUtc ELSE NULL END
     WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId;

    INSERT dbo.KB_AppointmentStatusHistory (TenantId, AppointmentId, FromStatusCode, ToStatusCode, SubStatusCode, Reason, ChangedByUserId)
    VALUES (@TenantId, @AppointmentId, @FromStatus, @ToStatusCode, @SubStatusCode, @Reason, @ActorUserId);

    INSERT dbo.KB_OutboxEvents (TenantId, EventType, AggregateType, AggregateId, PayloadJson)
    VALUES (@TenantId, CASE WHEN @IsCancellation = 1 THEN 'AppointmentCancelled' ELSE 'AppointmentStatusChanged' END, 'Appointment', @AppointmentId,
            (SELECT @FromStatus AS fromStatus, @ToStatusCode AS toStatus, @SubStatusCode AS subStatus FOR JSON PATH, WITHOUT_ARRAY_WRAPPER));

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, CASE WHEN @ActorUserId IS NULL THEN 'System' ELSE 'User' END,
            'Appointment.Status.' + @ToStatusCode, 'Appointment', CAST(@AppointmentId AS VARCHAR (64)));

    COMMIT;

    SELECT RowVersion FROM dbo.KB_Appointments WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId;
END
