CREATE OR ALTER PROCEDURE dbo.KB_SP_Tenant_ApplyTemplate
    @TenantId     INT,
    @ActorUserId  BIGINT,
    @IndustryId   SMALLINT
AS
/*  Purpose : Set the business's industry and pin the current published version of that industry's template.
              Copies the template's field definitions (with labels and options) into the business's custom
              fields when the business does not already have a field with the same key. Existing fields and
              values are never removed. Adds the template's resource types the business does not have yet.
    Tenancy : Tenant-scoped. The actor needs Business.Manage in this business (50403 otherwise).
    Errors  : 50400 IndustryNotAvailable, 50403.
    Result  : One row: TemplateVersionId.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Business.Manage'))
        THROW 50403, N'Not allowed to manage this business.', 1;

    DECLARE @TemplateVersionId INT = (
        SELECT t.CurrentPublishedVersionId
          FROM dbo.KB_Industries AS i
          JOIN dbo.KB_DiaryTemplates AS t ON t.TemplateId = i.DefaultTemplateId
         WHERE i.IndustryId = @IndustryId AND i.IsActive = 1);

    IF @TemplateVersionId IS NULL
        THROW 50400, N'IndustryNotAvailable', 1;

    BEGIN TRAN;

    UPDATE dbo.KB_Tenants
       SET IndustryId = @IndustryId, TemplateVersionId = @TemplateVersionId,
           ModifiedUtc = SYSUTCDATETIME(), ModifiedByUserId = @ActorUserId
     WHERE TenantId = @TenantId;

    DECLARE @Added TABLE (CustomFieldDefinitionId INT NOT NULL, EntityType VARCHAR (20) NOT NULL, FieldKey VARCHAR (50) NOT NULL);

    INSERT dbo.KB_CustomFieldDefinitions
        (TenantId, EntityType, FieldKey, DataType, IsRequired, MaxLength, MinValue, MaxValue, CountsAsAttendees,
         ShowInDiary, ShowInPublicBooking, SortOrder, SourceTemplateVersionId)
    OUTPUT inserted.CustomFieldDefinitionId, inserted.EntityType, inserted.FieldKey INTO @Added
    SELECT @TenantId, f.EntityType, f.FieldKey, f.DataType, f.IsRequired, f.MaxLength, f.MinValue, f.MaxValue, f.CountsAsAttendees,
           f.ShowInDiary, f.ShowInPublicBooking, f.SortOrder, @TemplateVersionId
      FROM dbo.KB_TemplateFieldDefinitions AS f
     WHERE f.TemplateVersionId = @TemplateVersionId
       AND NOT EXISTS (SELECT 1 FROM dbo.KB_CustomFieldDefinitions AS d
                        WHERE d.TenantId = @TenantId AND d.EntityType = f.EntityType AND d.FieldKey = f.FieldKey);

    INSERT dbo.KB_CustomFieldLabels (TenantId, CustomFieldDefinitionId, Culture, Label)
    SELECT @TenantId, a.CustomFieldDefinitionId, tr.Culture, LEFT(tr.TextValue, 200)
      FROM @Added AS a
      JOIN dbo.KB_Translations AS tr
        ON tr.ScopeCode = 'TemplateVersion' AND tr.ScopeId = @TemplateVersionId AND tr.TextKey = 'Field.' + a.FieldKey + '.Label';

    INSERT dbo.KB_CustomFieldOptions (TenantId, CustomFieldDefinitionId, OptionKey, SortOrder)
    SELECT @TenantId, a.CustomFieldDefinitionId, o.OptionKey, o.SortOrder
      FROM @Added AS a
      JOIN dbo.KB_TemplateFieldOptions AS o
        ON o.TemplateVersionId = @TemplateVersionId AND o.EntityType = a.EntityType AND o.FieldKey = a.FieldKey;

    INSERT dbo.KB_CustomFieldOptionLabels (TenantId, CustomFieldOptionId, Culture, Label)
    SELECT @TenantId, o.CustomFieldOptionId, tr.Culture, LEFT(tr.TextValue, 200)
      FROM dbo.KB_CustomFieldOptions AS o
      JOIN @Added AS a ON a.CustomFieldDefinitionId = o.CustomFieldDefinitionId
      JOIN dbo.KB_Translations AS tr
        ON tr.ScopeCode = 'TemplateVersion' AND tr.ScopeId = @TemplateVersionId
       AND tr.TextKey = 'Field.' + a.FieldKey + '.Option.' + o.OptionKey + '.Label'
     WHERE o.TenantId = @TenantId;

    -- The template's resource types become the business's, named by terminology (Term.ResourceType.<Key>).
    INSERT dbo.KB_ResourceTypes (TenantId, TypeKey, Name, IsPooled, DefaultCapacity, SortOrder)
    SELECT @TenantId, rt.ResourceTypeKey, NULL, rt.IsPooled, rt.DefaultCapacity, rt.SortOrder
      FROM dbo.KB_TemplateDefaultResourceTypes AS rt
     WHERE rt.TemplateVersionId = @TemplateVersionId
       AND NOT EXISTS (SELECT 1 FROM dbo.KB_ResourceTypes AS x WHERE x.TenantId = @TenantId AND x.TypeKey = rt.ResourceTypeKey);

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId, DetailsJson)
    VALUES (@TenantId, @ActorUserId, 'User', 'Tenant.TemplateApplied', 'Tenant', CAST(@TenantId AS VARCHAR (64)),
            (SELECT @IndustryId AS industryId, @TemplateVersionId AS templateVersionId FOR JSON PATH, WITHOUT_ARRAY_WRAPPER));

    COMMIT;

    SELECT @TemplateVersionId AS TemplateVersionId;
END
