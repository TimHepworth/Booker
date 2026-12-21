CREATE OR ALTER PROCEDURE dbo.KB_SP_Resource_List
    @TenantId         INT,
    @IncludeInactive  BIT = 0
AS
/*  Purpose : The business's rooms, chairs, bays, equipment and other resources.
    Tenancy : Tenant-scoped.
*/
BEGIN
    SET NOCOUNT ON;

    SELECT r.ResourceId, r.PublicId, r.ResourceTypeId, rt.TypeKey, rt.Name AS TypeName, r.LocationId, r.Name, r.Capacity, r.ColourKey, r.IsBookable, r.IsActive, r.SortOrder, r.RowVersion
      FROM dbo.KB_Resources AS r
      JOIN dbo.KB_ResourceTypes AS rt ON rt.TenantId = r.TenantId AND rt.ResourceTypeId = r.ResourceTypeId
     WHERE r.TenantId = @TenantId AND (@IncludeInactive = 1 OR r.IsActive = 1)
     ORDER BY rt.SortOrder, r.SortOrder, r.Name;
END
