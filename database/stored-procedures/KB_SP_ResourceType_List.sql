CREATE OR ALTER PROCEDURE dbo.KB_SP_ResourceType_List
    @TenantId  INT
AS
/*  Purpose : The business's resource types (from its template, plus its own).
    Tenancy : Tenant-scoped.
*/
BEGIN
    SET NOCOUNT ON;

    SELECT ResourceTypeId, TypeKey, Name, IsPooled, DefaultCapacity, SortOrder, IsActive
      FROM dbo.KB_ResourceTypes WHERE TenantId = @TenantId
     ORDER BY SortOrder, TypeKey;
END
