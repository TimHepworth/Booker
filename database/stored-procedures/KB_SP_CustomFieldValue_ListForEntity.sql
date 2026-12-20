CREATE OR ALTER PROCEDURE dbo.KB_SP_CustomFieldValue_ListForEntity
    @TenantId    INT,
    @EntityType  VARCHAR (20),
    @EntityId    BIGINT
AS
/*  Purpose : The custom field values stored for one entity.
    Tenancy : Tenant-scoped. @TenantId comes from the server-side tenant context only.
*/
BEGIN
    SET NOCOUNT ON;

    SELECT v.CustomFieldDefinitionId, d.FieldKey, d.DataType, v.ValueText, v.ValueNumber, v.ValueDate, v.ValueBit, o.OptionKey
      FROM dbo.KB_CustomFieldValues AS v
      JOIN dbo.KB_CustomFieldDefinitions AS d ON d.TenantId = v.TenantId AND d.CustomFieldDefinitionId = v.CustomFieldDefinitionId
      LEFT JOIN dbo.KB_CustomFieldOptions AS o ON o.TenantId = v.TenantId AND o.CustomFieldOptionId = v.CustomFieldOptionId
     WHERE v.TenantId = @TenantId AND d.EntityType = @EntityType AND v.EntityId = @EntityId
     ORDER BY d.SortOrder, d.FieldKey;
END
