CREATE OR ALTER PROCEDURE dbo.KB_SP_CustomFieldDefinition_List
    @TenantId    INT,
    @EntityType  VARCHAR (20) = NULL
AS
/*  Purpose : The business's custom field definitions (all entities, or one), with labels and options.
    Tenancy : Tenant-scoped. @TenantId comes from the server-side tenant context only.
    Result  : 1 definitions; 2 labels; 3 options; 4 option labels.
*/
BEGIN
    SET NOCOUNT ON;

    SELECT CustomFieldDefinitionId, EntityType, FieldKey, DataType, IsRequired, MaxLength, MinValue, MaxValue,
           CountsAsAttendees, ShowInDiary, ShowInPublicBooking, SortOrder, IsActive, SourceTemplateVersionId, RowVersion
      FROM dbo.KB_CustomFieldDefinitions
     WHERE TenantId = @TenantId AND (@EntityType IS NULL OR EntityType = @EntityType)
     ORDER BY EntityType, SortOrder, FieldKey;

    SELECT l.CustomFieldDefinitionId, l.Culture, l.Label
      FROM dbo.KB_CustomFieldLabels AS l
      JOIN dbo.KB_CustomFieldDefinitions AS d ON d.TenantId = l.TenantId AND d.CustomFieldDefinitionId = l.CustomFieldDefinitionId
     WHERE l.TenantId = @TenantId AND (@EntityType IS NULL OR d.EntityType = @EntityType);

    SELECT o.CustomFieldOptionId, o.CustomFieldDefinitionId, o.OptionKey, o.SortOrder, o.IsActive
      FROM dbo.KB_CustomFieldOptions AS o
      JOIN dbo.KB_CustomFieldDefinitions AS d ON d.TenantId = o.TenantId AND d.CustomFieldDefinitionId = o.CustomFieldDefinitionId
     WHERE o.TenantId = @TenantId AND (@EntityType IS NULL OR d.EntityType = @EntityType)
     ORDER BY o.CustomFieldDefinitionId, o.SortOrder;

    SELECT ol.CustomFieldOptionId, ol.Culture, ol.Label
      FROM dbo.KB_CustomFieldOptionLabels AS ol
      JOIN dbo.KB_CustomFieldOptions AS o ON o.TenantId = ol.TenantId AND o.CustomFieldOptionId = ol.CustomFieldOptionId
      JOIN dbo.KB_CustomFieldDefinitions AS d ON d.TenantId = o.TenantId AND d.CustomFieldDefinitionId = o.CustomFieldDefinitionId
     WHERE ol.TenantId = @TenantId AND (@EntityType IS NULL OR d.EntityType = @EntityType);
END
