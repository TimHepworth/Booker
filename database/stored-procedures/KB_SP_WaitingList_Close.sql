CREATE OR ALTER PROCEDURE dbo.KB_SP_WaitingList_Close
    @TenantId             INT,
    @ActorUserId          BIGINT = NULL,
    @WaitingListEntryId   BIGINT,
    @ExpectedStatus       VARCHAR (10),
    @Status               VARCHAR (10),
    @ResultAppointmentId  BIGINT = NULL
AS
/*  Purpose : Close a waiting-list entry: Accepted (with the appointment booked), Declined or Removed. The entry must
              still be in @ExpectedStatus, and an offer must not have expired, so a late acceptance fails cleanly.
    Tenancy : Tenant-scoped. Needs Appointments.Manage when there is an actor.
    Errors  : 50400 WaitingList.StatusInvalid / WaitingList.OfferExpired; 50403; 50404.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @ActorUserId IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Appointments.Manage'))
        THROW 50403, N'Not allowed.', 1;
    IF @Status NOT IN ('Accepted', 'Declined', 'Removed')
        THROW 50400, N'WaitingList.StatusInvalid', 1;

    BEGIN TRAN;

    DECLARE @Current VARCHAR (10), @Expires DATETIME2 (0);
    SELECT @Current = Status, @Expires = OfferExpiresUtc
      FROM dbo.KB_WaitingListEntries WITH (UPDLOCK, ROWLOCK)
     WHERE TenantId = @TenantId AND WaitingListEntryId = @WaitingListEntryId;
    IF @Current IS NULL
        THROW 50404, N'Waiting-list entry not found.', 1;
    IF @Current <> @ExpectedStatus
        THROW 50400, N'WaitingList.StatusInvalid', 1;
    IF @Status = 'Accepted' AND @Current = 'Offered' AND @Expires <= SYSUTCDATETIME()
        THROW 50400, N'WaitingList.OfferExpired', 1;
    IF @ResultAppointmentId IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM dbo.KB_Appointments WHERE TenantId = @TenantId AND AppointmentId = @ResultAppointmentId)
        THROW 50404, N'Appointment not found.', 1;

    UPDATE dbo.KB_WaitingListEntries
       SET Status = @Status, ClosedUtc = SYSUTCDATETIME(), ResultAppointmentId = @ResultAppointmentId
     WHERE TenantId = @TenantId AND WaitingListEntryId = @WaitingListEntryId;

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, CASE WHEN @ActorUserId IS NULL THEN 'System' ELSE 'User' END,
            'WaitingList.' + @Status, 'WaitingListEntry', CAST(@WaitingListEntryId AS VARCHAR (64)));

    COMMIT;
END
