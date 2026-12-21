CREATE OR ALTER PROCEDURE dbo.KB_SP_Service_Create
    @TenantId            INT,
    @ActorUserId         BIGINT,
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
    @SourceServiceKey    VARCHAR (50) = NULL,
    @ServiceId           INT OUTPUT
AS
/*  Purpose : Add a service with its requirements. Prices are in the business's currency.
    Tenancy : Tenant-scoped. Category and resource types must belong to @TenantId (50404). Needs Services.Manage.
    Errors  : 50400 RequirementInvalid; 50403; 50404.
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

    INSERT dbo.KB_Services
        (TenantId, ServiceCategoryId, Name, Description, DurationMinutes, PricingMode, PriceAmount, CurrencyCode,
         PreparationMinutes, CleanupMinutes, Capacity, ColourKey, IsOnlineBookable, SortOrder, SourceServiceKey, CreatedByUserId)
    SELECT @TenantId, @ServiceCategoryId, @Name, @Description, @DurationMinutes, @PricingMode,
           CASE WHEN @PricingMode = 'Free' THEN NULL ELSE ISNULL(@PriceAmount, 0) END, t.CurrencyCode,
           @PreparationMinutes, @CleanupMinutes, @Capacity, @ColourKey, @IsOnlineBookable, @SortOrder, @SourceServiceKey, @ActorUserId
      FROM dbo.KB_Tenants AS t WHERE t.TenantId = @TenantId;
    SET @ServiceId = SCOPE_IDENTITY();

    DELETE dbo.KB_ServiceRequirements WHERE TenantId = @TenantId AND ServiceId = @ServiceId;
    INSERT dbo.KB_ServiceRequirements (TenantId, ServiceId, Ordinal, Kind, ResourceTypeId, Quantity, OffsetMinutes, DurationMinutes)
    SELECT @TenantId, @ServiceId, Ordinal, Kind, ResourceTypeId, Quantity, OffsetMinutes, DurationMinutes FROM @Requirements;

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, 'User', 'Service.Created', 'Service', CAST(@ServiceId AS VARCHAR (64)));

    COMMIT;
END
