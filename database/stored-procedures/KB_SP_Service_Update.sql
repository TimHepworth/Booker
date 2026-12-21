CREATE OR ALTER PROCEDURE dbo.KB_SP_Service_Update
    @TenantId            INT,
    @ActorUserId         BIGINT,
    @ServiceId           INT,
    @ExpectedRowVersion  BINARY (8),
    @ServiceCategoryId   INT = NULL,
    @Name                NVARCHAR (200),
    @Description         NVARCHAR (2000) = NULL,
    @DurationMinutes     SMALLINT,
    @PricingMode         VARCHAR (10),
    @PriceAmount         DECIMAL (19, 4) = NULL,
    @PreparationMinutes  SMALLINT,
    @CleanupMinutes      SMALLINT,
    @Capacity            SMALLINT,
    @ColourKey           VARCHAR (20),
    @IsOnlineBookable    BIT,
    @SortOrder           SMALLINT,
    @Requirements        dbo.KB_TT_ServiceRequirement READONLY,
    @IsActive            BIT
AS
/*  Purpose : Change a service and replace its requirements, or switch it off (never deleted). Existing
              appointments keep the durations and prices they were booked with.
    Tenancy : Tenant-scoped. Needs Services.Manage.
    Errors  : 50400; 50403; 50404; 50409.
    Result  : One row: RowVersion.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Services.Manage'))
        THROW 50403, N'Not allowed.', 1;
    IF @ServiceCategoryId IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM dbo.KB_ServiceCategories WHERE TenantId = @TenantId AND ServiceCategoryId = @ServiceCategoryId)
        THROW 50404, N'Category not found.', 1;
    IF EXISTS (SELECT 1 FROM @Requirements AS q
                WHERE q.ResourceTypeId IS NOT NULL
                  AND NOT EXISTS (SELECT 1 FROM dbo.KB_ResourceTypes AS t WHERE t.TenantId = @TenantId AND t.ResourceTypeId = q.ResourceTypeId))
        THROW 50404, N'Resource type not found.', 1;
    IF EXISTS (SELECT 1 FROM @Requirements WHERE NOT ((Kind = 'Staff' AND ResourceTypeId IS NULL) OR (Kind = 'Resource' AND ResourceTypeId IS NOT NULL))
                                              OR Quantity NOT BETWEEN 1 AND 20
                                              OR OffsetMinutes < 0 OR OffsetMinutes >= @DurationMinutes
                                              OR OffsetMinutes + ISNULL(DurationMinutes, 0) > @DurationMinutes
                                              OR DurationMinutes < 5)
        THROW 50400, N'RequirementInvalid', 1;

    BEGIN TRAN;

    UPDATE dbo.KB_Services
       SET ServiceCategoryId = @ServiceCategoryId, Name = @Name, Description = @Description, DurationMinutes = @DurationMinutes,
           PricingMode = @PricingMode, PriceAmount = CASE WHEN @PricingMode = 'Free' THEN NULL ELSE ISNULL(@PriceAmount, 0) END,
           PreparationMinutes = @PreparationMinutes, CleanupMinutes = @CleanupMinutes, Capacity = @Capacity,
           ColourKey = @ColourKey, IsOnlineBookable = @IsOnlineBookable, SortOrder = @SortOrder, IsActive = @IsActive,
           ModifiedUtc = SYSUTCDATETIME(), ModifiedByUserId = @ActorUserId
     WHERE TenantId = @TenantId AND ServiceId = @ServiceId AND RowVersion = @ExpectedRowVersion;

    IF @@ROWCOUNT = 0
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM dbo.KB_Services WHERE TenantId = @TenantId AND ServiceId = @ServiceId)
            THROW 50404, N'Service not found.', 1;
        THROW 50409, N'Service was changed by someone else.', 1;
    END

    DELETE dbo.KB_ServiceRequirements WHERE TenantId = @TenantId AND ServiceId = @ServiceId;
    INSERT dbo.KB_ServiceRequirements (TenantId, ServiceId, Ordinal, Kind, ResourceTypeId, Quantity, OffsetMinutes, DurationMinutes)
    SELECT @TenantId, @ServiceId, Ordinal, Kind, ResourceTypeId, Quantity, OffsetMinutes, DurationMinutes FROM @Requirements;

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, 'User', 'Service.Updated', 'Service', CAST(@ServiceId AS VARCHAR (64)));

    COMMIT;

    SELECT RowVersion FROM dbo.KB_Services WHERE TenantId = @TenantId AND ServiceId = @ServiceId;
END
