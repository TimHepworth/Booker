CREATE OR ALTER PROCEDURE dbo.KB_SP_Resource_Update
    @TenantId            INT,
    @ActorUserId         BIGINT,
    @ResourceId          INT,
    @ExpectedRowVersion  BINARY (8),
    @ResourceTypeId      INT,
    @LocationId          INT = NULL,
    @Name                NVARCHAR (200),
    @Capacity            SMALLINT,
    @ColourKey           VARCHAR (20),
    @IsBookable          BIT,
    @SortOrder           SMALLINT,
    @IsActive            BIT
AS
/*  Purpose : Change a resource, or switch it off (never deleted: appointments refer to it).
    Tenancy : Tenant-scoped. Needs Resources.Manage.
    Errors  : 50403, 50404, 50409; 52001 MaximumBookableResources.
    Result  : One row: RowVersion.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Resources.Manage'))
        THROW 50403, N'Not allowed.', 1;
    IF NOT EXISTS (SELECT 1 FROM dbo.KB_ResourceTypes WHERE TenantId = @TenantId AND ResourceTypeId = @ResourceTypeId)
        THROW 50404, N'Resource type not found.', 1;
    IF @LocationId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM dbo.KB_Locations WHERE TenantId = @TenantId AND LocationId = @LocationId)
        THROW 50404, N'Location not found.', 1;

    BEGIN TRAN;

    -- Making a resource bookable (or active and bookable) again counts against the plan's resource limit.
    IF @IsBookable = 1 AND @IsActive = 1
       AND EXISTS (SELECT 1 FROM dbo.KB_Resources WHERE TenantId = @TenantId AND ResourceId = @ResourceId AND (IsBookable = 0 OR IsActive = 0))
        EXEC dbo.KB_SP_SubscriptionLimit_Ensure @TenantId = @TenantId, @FeatureKey = 'MaximumBookableResources';

    UPDATE dbo.KB_Resources
       SET ResourceTypeId = @ResourceTypeId, LocationId = @LocationId, Name = @Name, Capacity = @Capacity,
           ColourKey = @ColourKey, IsBookable = @IsBookable, SortOrder = @SortOrder, IsActive = @IsActive,
           ModifiedUtc = SYSUTCDATETIME(), ModifiedByUserId = @ActorUserId
     WHERE TenantId = @TenantId AND ResourceId = @ResourceId AND RowVersion = @ExpectedRowVersion;

    IF @@ROWCOUNT = 0
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM dbo.KB_Resources WHERE TenantId = @TenantId AND ResourceId = @ResourceId)
            THROW 50404, N'Resource not found.', 1;
        THROW 50409, N'Resource was changed by someone else.', 1;
    END

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, 'User', 'Resource.Updated', 'Resource', CAST(@ResourceId AS VARCHAR (64)));

    COMMIT;

    SELECT RowVersion FROM dbo.KB_Resources WHERE TenantId = @TenantId AND ResourceId = @ResourceId;
END
