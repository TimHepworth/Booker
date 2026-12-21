CREATE OR ALTER PROCEDURE dbo.KB_SP_Resource_Create
    @TenantId            INT,
    @ActorUserId         BIGINT,
    @ResourceTypeId      INT,
    @LocationId          INT = NULL,
    @Name                NVARCHAR (200),
    @Capacity            SMALLINT,
    @ColourKey           VARCHAR (20),
    @IsBookable          BIT,
    @SortOrder           SMALLINT,
    @ResourceId          INT OUTPUT
AS
/*  Purpose : Add a resource.
    Tenancy : Tenant-scoped. Type and location must belong to @TenantId (50404). Needs Resources.Manage.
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

    -- Bookable resources count against the plan's resource limit (52001 MaximumBookableResources).
    IF @IsBookable = 1
        EXEC dbo.KB_SP_SubscriptionLimit_Ensure @TenantId = @TenantId, @FeatureKey = 'MaximumBookableResources';

    INSERT dbo.KB_Resources (TenantId, ResourceTypeId, LocationId, Name, Capacity, ColourKey, IsBookable, SortOrder, CreatedByUserId)
    VALUES (@TenantId, @ResourceTypeId, @LocationId, @Name, @Capacity, @ColourKey, @IsBookable, @SortOrder, @ActorUserId);
    SET @ResourceId = SCOPE_IDENTITY();

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, 'User', 'Resource.Created', 'Resource', CAST(@ResourceId AS VARCHAR (64)));

    COMMIT;
END
