CREATE OR ALTER PROCEDURE dbo.KB_SP_Staff_Update
    @TenantId            INT,
    @ActorUserId         BIGINT,
    @StaffId             INT,
    @ExpectedRowVersion  BINARY (8),
    @DisplayName         NVARCHAR (200),
    @Email               NVARCHAR (256) = NULL,
    @Phone               NVARCHAR (40) = NULL,
    @ColourKey           VARCHAR (20),
    @IsBookable          BIT,
    @SortOrder           SMALLINT,
    @UserId              BIGINT = NULL,
    @IsActive            BIT
AS
/*  Purpose : Change a staff member's details, or switch them off (never deleted: appointments refer to them).
    Tenancy : Tenant-scoped. The actor needs Staff.Manage (50403 otherwise).
    Errors  : 50403, 50404, 50409, 2601; 52001 MaximumStaff.
    Result  : One row: RowVersion.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Staff.Manage'))
        THROW 50403, N'Not allowed.', 1;
    IF @UserId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM dbo.KB_TenantUsers WHERE TenantId = @TenantId AND UserId = @UserId)
        THROW 50404, N'User is not a member of this business.', 1;

    BEGIN TRAN;

    -- Making a staff member bookable (or active and bookable) again counts against the plan's staff limit.
    IF @IsBookable = 1 AND @IsActive = 1
       AND EXISTS (SELECT 1 FROM dbo.KB_Staff WHERE TenantId = @TenantId AND StaffId = @StaffId AND (IsBookable = 0 OR IsActive = 0))
        EXEC dbo.KB_SP_SubscriptionLimit_Ensure @TenantId = @TenantId, @FeatureKey = 'MaximumStaff';

    UPDATE dbo.KB_Staff
       SET UserId = @UserId, DisplayName = @DisplayName, Email = @Email, Phone = @Phone, ColourKey = @ColourKey,
           IsBookable = @IsBookable, SortOrder = @SortOrder, IsActive = @IsActive,
           ModifiedUtc = SYSUTCDATETIME(), ModifiedByUserId = @ActorUserId
     WHERE TenantId = @TenantId AND StaffId = @StaffId AND RowVersion = @ExpectedRowVersion;

    IF @@ROWCOUNT = 0
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM dbo.KB_Staff WHERE TenantId = @TenantId AND StaffId = @StaffId)
            THROW 50404, N'Staff member not found.', 1;
        THROW 50409, N'Staff member was changed by someone else.', 1;
    END

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, 'User', 'Staff.Updated', 'Staff', CAST(@StaffId AS VARCHAR (64)));

    COMMIT;

    SELECT RowVersion FROM dbo.KB_Staff WHERE TenantId = @TenantId AND StaffId = @StaffId;
END
