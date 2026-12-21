CREATE OR ALTER PROCEDURE dbo.KB_SP_TemplateVersion_Import
    @SourceJson         NVARCHAR (MAX),
    @SourceHash         BINARY (32),
    @TemplateVersionId  INT OUTPUT
AS
/*  Purpose : Import a template version from its JSON (TEMPLATE_SCHEMA §3) as a Draft, shredding it into the
              relational tables with OPENJSON. Re-importing the same code and version replaces a Draft.
              The C# TemplateValidator runs first; this procedure repeats the checks that protect integrity.
    Tenancy : Platform. Deployment and platform administration only.
    Errors  : 50400 (reason code in the message), 50410 (version already published or retired).
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF ISJSON(@SourceJson) <> 1
        THROW 50400, N'TemplateJsonInvalid', 1;

    DECLARE @Code           VARCHAR (100) = JSON_VALUE(@SourceJson, '$.template.code'),
            @Version        INT           = TRY_CONVERT(INT, JSON_VALUE(@SourceJson, '$.template.version')),
            @CategoryCode   VARCHAR (50)  = JSON_VALUE(@SourceJson, '$.template.category'),
            @SchemaVersion  VARCHAR (10)  = JSON_VALUE(@SourceJson, '$.schemaVersion');

    IF @Code IS NULL OR @Version IS NULL OR @Version < 1
        THROW 50400, N'TemplateHeaderInvalid', 1;
    IF @SchemaVersion IS NULL OR @SchemaVersion NOT LIKE '1.%'
        THROW 50400, N'SchemaUnsupportedVersion', 1;

    DECLARE @CategoryId SMALLINT = (SELECT BusinessCategoryId FROM dbo.KB_BusinessCategories WHERE Code = @CategoryCode);
    IF @CategoryId IS NULL
        THROW 50400, N'TemplateCategoryUnknown', 1;

    IF EXISTS (SELECT 1 FROM OPENJSON(@SourceJson, '$.template.industries') AS j
                LEFT JOIN dbo.KB_Industries AS i ON i.Code = j.[value] COLLATE DATABASE_DEFAULT
               WHERE i.IndustryId IS NULL)
        THROW 50400, N'TemplateIndustryUnknown', 1;

    IF EXISTS (SELECT 1 FROM OPENJSON(@SourceJson, '$.capabilities') AS j
                LEFT JOIN dbo.KB_Capabilities AS c ON c.Code = j.[key] COLLATE DATABASE_DEFAULT AND c.IsActive = 1
               WHERE c.CapabilityId IS NULL)
        THROW 50400, N'CapabilityUnknown', 1;

    BEGIN TRAN;

    DECLARE @TemplateId INT, @ExistingCategoryId SMALLINT;
    SELECT @TemplateId = TemplateId, @ExistingCategoryId = BusinessCategoryId
      FROM dbo.KB_DiaryTemplates WITH (UPDLOCK, HOLDLOCK)
     WHERE Code = @Code;

    IF @TemplateId IS NULL
    BEGIN
        INSERT dbo.KB_DiaryTemplates (Code, BusinessCategoryId) VALUES (@Code, @CategoryId);
        SET @TemplateId = SCOPE_IDENTITY();
    END
    ELSE IF @ExistingCategoryId <> @CategoryId
        THROW 50400, N'TemplateCategoryChanged', 1;

    DECLARE @ExistingVersionId INT, @ExistingStatus VARCHAR (20);
    SELECT @ExistingVersionId = TemplateVersionId, @ExistingStatus = StatusCode
      FROM dbo.KB_DiaryTemplateVersions
     WHERE TemplateId = @TemplateId AND VersionNumber = @Version;

    IF @ExistingStatus IN ('Published', 'Retired')
        THROW 50410, N'TemplateVersionImmutable', 1;

    IF EXISTS (SELECT 1 FROM dbo.KB_DiaryTemplateVersions
                WHERE TemplateId = @TemplateId AND VersionNumber > @Version AND StatusCode <> 'Draft')
        THROW 50400, N'TemplateVersionNotIncreasing', 1;

    IF @ExistingVersionId IS NOT NULL
    BEGIN
        -- Replace the draft.
        DELETE dbo.KB_Translations WHERE ScopeCode = 'TemplateVersion' AND ScopeId = @ExistingVersionId;
        DELETE dbo.KB_IndustryTerminology WHERE ScopeCode = 'TemplateVersion' AND ScopeId = @ExistingVersionId;
        DELETE dbo.KB_TemplateStatuses WHERE TemplateVersionId = @ExistingVersionId;
        DELETE dbo.KB_TemplateFieldOptions WHERE TemplateVersionId = @ExistingVersionId;
        DELETE dbo.KB_TemplateFieldDefinitions WHERE TemplateVersionId = @ExistingVersionId;
        DELETE dbo.KB_TemplateServiceRequirements WHERE TemplateVersionId = @ExistingVersionId;
        DELETE dbo.KB_TemplateDefaultServices WHERE TemplateVersionId = @ExistingVersionId;
        DELETE dbo.KB_TemplateDefaultResourceTypes WHERE TemplateVersionId = @ExistingVersionId;
        DELETE dbo.KB_DiaryTemplateFeatures WHERE TemplateVersionId = @ExistingVersionId;
        DELETE dbo.KB_DiaryTemplateVersions WHERE TemplateVersionId = @ExistingVersionId;
    END

    -- Defaults below match TemplateDocument (C#) for optional properties.
    INSERT dbo.KB_DiaryTemplateVersions
        (TemplateId, VersionNumber, SchemaVersion, DefaultDiaryView, MobileDefaultView, DiaryColumnType,
         DefaultDurationMinutes, SlotIntervalMinutes, DayStartLocal, DayEndLocal,
         MinNoticeMinutes, MaxAdvanceDays, CancellationNoticeMinutes, DefaultInitialStatus, PublicInitialStatus,
         AllowDoubleBookingByStaff, PublicBookingStepsJson, DisplayConfigJson, OverridableJson, SourceJson, SourceHash)
    SELECT @TemplateId, @Version, @SchemaVersion, d.DefaultView, ISNULL(d.MobileDefaultView, 'Agenda'), d.ColumnType,
           d.DefaultDurationMinutes, d.SlotIntervalMinutes, ISNULL(d.DayStartLocal, '08:00'), ISNULL(d.DayEndLocal, '20:00'),
           ISNULL(r.MinNoticeMinutes, 60), ISNULL(r.MaxAdvanceDays, 90), ISNULL(r.CancellationNoticeMinutes, 1440),
           ISNULL(r.DefaultInitialStatus, 'Confirmed'), ISNULL(r.PublicInitialStatus, 'Confirmed'), ISNULL(r.AllowDoubleBookingByStaff, 0),
           ISNULL(JSON_QUERY(@SourceJson, '$.publicBooking.steps'), N'[]'),
           ISNULL(JSON_QUERY(@SourceJson, '$.display'), N'{}'),
           ISNULL(JSON_QUERY(@SourceJson, '$.overridable'), N'[]'),
           @SourceJson, @SourceHash
      FROM OPENJSON(@SourceJson, '$.diary') WITH (
               DefaultView            VARCHAR (10) '$.defaultView',
               MobileDefaultView      VARCHAR (10) '$.mobileDefaultView',
               ColumnType             VARCHAR (10) '$.columnType',
               DefaultDurationMinutes SMALLINT     '$.defaultDurationMinutes',
               SlotIntervalMinutes    TINYINT      '$.slotIntervalMinutes',
               DayStartLocal          TIME (0)     '$.dayStartLocal',
               DayEndLocal            TIME (0)     '$.dayEndLocal') AS d
     OUTER APPLY (SELECT * FROM OPENJSON(@SourceJson, '$.bookingRules') WITH (
               MinNoticeMinutes          INT          '$.minNoticeMinutes',
               MaxAdvanceDays            SMALLINT     '$.maxAdvanceDays',
               CancellationNoticeMinutes INT          '$.cancellationNoticeMinutes',
               DefaultInitialStatus      VARCHAR (20) '$.defaultInitialStatus',
               PublicInitialStatus       VARCHAR (20) '$.publicInitialStatus',
               AllowDoubleBookingByStaff BIT          '$.allowDoubleBookingByStaff')) AS r;

    IF @@ROWCOUNT <> 1
        THROW 50400, N'TemplateDiaryMissing', 1;

    SET @TemplateVersionId = SCOPE_IDENTITY();

    INSERT dbo.KB_DiaryTemplateFeatures (TemplateVersionId, CapabilityId, IsEnabled, ParametersJson)
    SELECT @TemplateVersionId, c.CapabilityId, ISNULL(CAST(JSON_VALUE(j.[value], '$.enabled') AS BIT), 0),
           JSON_MODIFY(j.[value], '$.enabled', NULL)
      FROM OPENJSON(@SourceJson, '$.capabilities') AS j
      JOIN dbo.KB_Capabilities AS c ON c.Code = j.[key] COLLATE DATABASE_DEFAULT;

    INSERT dbo.KB_TemplateDefaultResourceTypes (TemplateVersionId, ResourceTypeKey, IsPooled, DefaultCapacity, SortOrder)
    SELECT @TemplateVersionId, x.TypeKey, ISNULL(x.Pooled, 0), ISNULL(x.DefaultCapacity, 1), CAST(j.[key] AS SMALLINT)
      FROM OPENJSON(@SourceJson, '$.resourceTypes') AS j
     CROSS APPLY OPENJSON(j.[value]) WITH (TypeKey VARCHAR (50) '$.key', Pooled BIT '$.pooled', DefaultCapacity SMALLINT '$.defaultCapacity') AS x;

    INSERT dbo.KB_TemplateDefaultServices
        (TemplateVersionId, ServiceKey, DurationMinutes, PricingMode, PriceAmount, PreparationMinutes, CleanupMinutes, Capacity, SortOrder)
    SELECT @TemplateVersionId, x.ServiceKey, x.DurationMinutes, ISNULL(x.PricingMode, 'Fixed'), x.Price,
           ISNULL(x.PreparationMinutes, 0), ISNULL(x.CleanupMinutes, 0), ISNULL(x.Capacity, 1), CAST(j.[key] AS SMALLINT)
      FROM OPENJSON(@SourceJson, '$.defaultServices') AS j
     CROSS APPLY OPENJSON(j.[value]) WITH (
               ServiceKey         VARCHAR (50)    '$.key',
               DurationMinutes    SMALLINT        '$.durationMinutes',
               PricingMode        VARCHAR (10)    '$.pricingMode',
               Price              DECIMAL (19, 4) '$.price',
               PreparationMinutes SMALLINT        '$.preparationMinutes',
               CleanupMinutes     SMALLINT        '$.cleanupMinutes',
               Capacity           SMALLINT        '$.capacity') AS x;

    INSERT dbo.KB_TemplateServiceRequirements (TemplateVersionId, ServiceKey, Ordinal, RequirementKind, ResourceTypeKey, Quantity)
    SELECT @TemplateVersionId, JSON_VALUE(s.[value], '$.key'), CAST(r.[key] AS TINYINT), x.Kind, x.ResourceTypeKey, ISNULL(x.Quantity, 1)
      FROM OPENJSON(@SourceJson, '$.defaultServices') AS s
     CROSS APPLY OPENJSON(s.[value], '$.requirements') AS r
     CROSS APPLY OPENJSON(r.[value]) WITH (Kind VARCHAR (10) '$.kind', ResourceTypeKey VARCHAR (50) '$.resourceTypeKey', Quantity TINYINT '$.quantity') AS x;

    INSERT dbo.KB_TemplateFieldDefinitions
        (TemplateVersionId, EntityType, FieldKey, DataType, IsRequired, MaxLength, MinValue, MaxValue,
         CountsAsAttendees, ShowInDiary, ShowInPublicBooking, SortOrder)
    SELECT @TemplateVersionId, x.EntityType, x.FieldKey, x.DataType, ISNULL(x.IsRequired, 0), x.MaxLength, x.MinValue, x.MaxValue,
           ISNULL(x.CountsAsAttendees, 0), ISNULL(x.ShowInDiary, 0), ISNULL(x.ShowInPublicBooking, 0), ISNULL(x.SortOrder, 0)
      FROM OPENJSON(@SourceJson, '$.fields') WITH (
               FieldKey            VARCHAR (50)    '$.key',
               EntityType          VARCHAR (20)    '$.entity',
               DataType            VARCHAR (20)    '$.type',
               IsRequired          BIT             '$.required',
               MaxLength           SMALLINT        '$.maxLength',
               MinValue            DECIMAL (19, 4) '$.min',
               MaxValue            DECIMAL (19, 4) '$.max',
               CountsAsAttendees   BIT             '$.countsAsAttendees',
               ShowInDiary         BIT             '$.showInDiary',
               ShowInPublicBooking BIT             '$.showInPublicBooking',
               SortOrder           SMALLINT        '$.sortOrder') AS x;

    INSERT dbo.KB_TemplateFieldOptions (TemplateVersionId, EntityType, FieldKey, OptionKey, SortOrder)
    SELECT @TemplateVersionId, JSON_VALUE(f.[value], '$.entity'), JSON_VALUE(f.[value], '$.key'), o.[value], CAST(o.[key] AS SMALLINT)
      FROM OPENJSON(@SourceJson, '$.fields') AS f
     CROSS APPLY OPENJSON(f.[value], '$.options') AS o;

    INSERT dbo.KB_TemplateStatuses (TemplateVersionId, StatusCode, BaseStatusCode, ColourKey, SortOrder)
    SELECT @TemplateVersionId, x.StatusCode, x.BaseStatus, ISNULL(x.ColourKey, 'slate'), CAST(j.[key] AS SMALLINT)
      FROM OPENJSON(@SourceJson, '$.statuses') AS j
     CROSS APPLY OPENJSON(j.[value]) WITH (StatusCode VARCHAR (50) '$.code', BaseStatus VARCHAR (20) '$.baseStatus', ColourKey VARCHAR (20) '$.colourKey') AS x;

    INSERT dbo.KB_IndustryTerminology (ScopeCode, ScopeId, TermKey, Culture, Singular, Plural)
    SELECT 'TemplateVersion', @TemplateVersionId, t.[key], c.[key], JSON_VALUE(t.[value], '$[0]'), JSON_VALUE(t.[value], '$[1]')
      FROM OPENJSON(@SourceJson, '$.terminology') AS c
     CROSS APPLY OPENJSON(c.[value]) AS t;

    INSERT dbo.KB_Translations (ScopeCode, ScopeId, TextKey, Culture, TextValue)
    SELECT 'TemplateVersion', @TemplateVersionId, t.[key], c.[key], t.[value]
      FROM OPENJSON(@SourceJson, '$.translations') AS c
     CROSS APPLY OPENJSON(c.[value]) AS t;

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId, DetailsJson)
    VALUES (NULL, NULL, 'System', 'TemplateVersion.Imported', 'TemplateVersion', CAST(@TemplateVersionId AS VARCHAR (64)),
            (SELECT @Code AS code, @Version AS version FOR JSON PATH, WITHOUT_ARRAY_WRAPPER));

    COMMIT;
END
