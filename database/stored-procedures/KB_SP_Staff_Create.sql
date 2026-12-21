CREATE OR ALTER PROCEDURE dbo.KB_SP_Staff_Create
    @TenantId            INT,
    @ActorUserId         BIGINT,
    @DisplayName         NVARCHAR (200),
    @Email               NVARCHAR (256) = NULL,
    @Phone               NVARCHAR (40) = NULL,
    @ColourKey           VARCHAR (20),
    @IsBookable          BIT,
    @SortOrder           SMALLINT,
    @UserId              BIGINT = NULL,
    @StaffId             INT OUTPUT
AS
/*  Purpose : Add a staff member, optionally linked to a user who belongs to the business.
    Tenancy : Tenant-scoped. The actor needs Staff.Manage (50403 otherwise).
    Errors  : 50403; 50404 (user not a member); 2601 (user already linked to a staff member); 52001 MaximumStaff.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Staff.Manage'))
        THROW 50403, N'Not allowed.', 1;
    IF @UserId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM dbo.KB_TenantUsers WHERE TenantId = @TenantId AND UserId = @UserId)
        THROW 50404, N'User is not a member of this business.', 1;

    BEGIN TRAN;

    -- Bookable staff count against the plan's staff limit (52001 MaximumStaff).
    IF @IsBookable = 1
        EXEC dbo.KB_SP_SubscriptionLimit_Ensure @TenantId = @TenantId, @FeatureKey = 'MaximumStaff';

    INSERT dbo.KB_Staff (TenantId, UserId, DisplayName, Email, Phone, ColourKey, IsBookable, SortOrder, CreatedByUserId)
    VALUES (@TenantId, @UserId, @DisplayName, @Email, @Phone, @ColourKey, @IsBookable, @SortOrder, @ActorUserId);
    SET @StaffId = SCOPE_IDENTITY();

    -- A business with one location puts new staff there.
    IF (SELECT COUNT(*) FROM dbo.KB_Locations WHERE TenantId = @TenantId AND IsActive = 1) = 1
        INSERT dbo.KB_StaffLocations (TenantId, StaffId, LocationId)
        SELECT @TenantId, @StaffId, LocationId FROM dbo.KB_Locations WHERE TenantId = @TenantId AND IsActive = 1;

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, 'User', 'Staff.Created', 'Staff', CAST(@StaffId AS VARCHAR (64)));

    COMMIT;
END
