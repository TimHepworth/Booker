CREATE OR ALTER PROCEDURE dbo.KB_SP_TemplateVersion_Get
    @TemplateVersionId  INT
AS
/*  Purpose : Load a template version from the relational tables (the runtime never reads SourceJson).
    Tenancy : Platform (read-only reference data). Cached by the application: published versions never change.
    Result  : 1 header (zero rows = not found); 2 capabilities; 3 resource types; 4 default services;
              5 service requirements; 6 fields; 7 field options; 8 sub-statuses; 9 terminology; 10 translations.
*/
BEGIN
    SET NOCOUNT ON;

    SELECT v.TemplateVersionId, t.Code AS TemplateCode, v.VersionNumber, v.SchemaVersion, v.StatusCode, c.Code AS CategoryCode,
           v.DefaultDiaryView, v.MobileDefaultView, v.DiaryColumnType, v.DefaultDurationMinutes, v.SlotIntervalMinutes,
           v.DayStartLocal, v.DayEndLocal, v.MinNoticeMinutes, v.MaxAdvanceDays, v.CancellationNoticeMinutes,
           v.DefaultInitialStatus, v.PublicInitialStatus, v.AllowDoubleBookingByStaff,
           v.PublicBookingStepsJson, v.DisplayConfigJson, v.OverridableJson, v.SourceHash, v.PublishedUtc
      FROM dbo.KB_DiaryTemplateVersions AS v
      JOIN dbo.KB_DiaryTemplates AS t ON t.TemplateId = v.TemplateId
      JOIN dbo.KB_BusinessCategories AS c ON c.BusinessCategoryId = t.BusinessCategoryId
     WHERE v.TemplateVersionId = @TemplateVersionId;

    SELECT c.Code AS CapabilityCode, f.IsEnabled, f.ParametersJson
      FROM dbo.KB_DiaryTemplateFeatures AS f
      JOIN dbo.KB_Capabilities AS c ON c.CapabilityId = f.CapabilityId
     WHERE f.TemplateVersionId = @TemplateVersionId
     ORDER BY c.CapabilityId;

    SELECT ResourceTypeKey, IsPooled, DefaultCapacity
      FROM dbo.KB_TemplateDefaultResourceTypes WHERE TemplateVersionId = @TemplateVersionId ORDER BY SortOrder;

    SELECT ServiceKey, DurationMinutes, PricingMode, PriceAmount, PreparationMinutes, CleanupMinutes, Capacity
      FROM dbo.KB_TemplateDefaultServices WHERE TemplateVersionId = @TemplateVersionId ORDER BY SortOrder;

    SELECT ServiceKey, RequirementKind, ResourceTypeKey, Quantity
      FROM dbo.KB_TemplateServiceRequirements WHERE TemplateVersionId = @TemplateVersionId ORDER BY ServiceKey, Ordinal;

    SELECT EntityType, FieldKey, DataType, IsRequired, MaxLength, MinValue, MaxValue, CountsAsAttendees,
           ShowInDiary, ShowInPublicBooking, SortOrder
      FROM dbo.KB_TemplateFieldDefinitions WHERE TemplateVersionId = @TemplateVersionId ORDER BY EntityType, SortOrder, FieldKey;

    SELECT EntityType, FieldKey, OptionKey
      FROM dbo.KB_TemplateFieldOptions WHERE TemplateVersionId = @TemplateVersionId ORDER BY EntityType, FieldKey, SortOrder;

    SELECT StatusCode, BaseStatusCode, ColourKey
      FROM dbo.KB_TemplateStatuses WHERE TemplateVersionId = @TemplateVersionId ORDER BY SortOrder;

    SELECT Culture, TermKey, Singular, Plural
      FROM dbo.KB_IndustryTerminology WHERE ScopeCode = 'TemplateVersion' AND ScopeId = @TemplateVersionId;

    SELECT Culture, TextKey, TextValue
      FROM dbo.KB_Translations WHERE ScopeCode = 'TemplateVersion' AND ScopeId = @TemplateVersionId;
END
