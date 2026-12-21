CREATE OR ALTER PROCEDURE dbo.KB_SP_ResourceCombination_List
    @TenantId  INT
AS
/*  Purpose : The business's resource combinations and their members.
    Tenancy : Tenant-scoped.
    Result  : 1 combinations; 2 members (ResourceCombinationId, ResourceId).
*/
BEGIN
    SET NOCOUNT ON;

    SELECT ResourceCombinationId, ResourceTypeId, Name, IsActive, SortOrder, RowVersion
      FROM dbo.KB_ResourceCombinations WHERE TenantId = @TenantId ORDER BY SortOrder, Name, ResourceCombinationId;

    SELECT ResourceCombinationId, ResourceId FROM dbo.KB_ResourceCombinationMembers WHERE TenantId = @TenantId ORDER BY ResourceCombinationId, ResourceId;
END
