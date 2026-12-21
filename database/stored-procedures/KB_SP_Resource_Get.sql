CREATE OR ALTER PROCEDURE dbo.KB_SP_Resource_Get
    @TenantId    INT,
    @ResourceId  INT
AS
/*  Purpose : One resource with its weekly availability and closures.
    Tenancy : Tenant-scoped.
    Result  : 1 resource (zero rows = not in this business); 2 weekly availability; 3 closures ending after now.
*/
BEGIN
    SET NOCOUNT ON;

    SELECT r.ResourceId, r.PublicId, r.ResourceTypeId, rt.TypeKey, rt.Name AS TypeName, r.LocationId, r.Name, r.Capacity, r.ColourKey, r.IsBookable, r.IsActive, r.SortOrder, r.RowVersion
      FROM dbo.KB_Resources AS r
      JOIN dbo.KB_ResourceTypes AS rt ON rt.TenantId = r.TenantId AND rt.ResourceTypeId = r.ResourceTypeId
     WHERE r.TenantId = @TenantId AND r.ResourceId = @ResourceId;

    SELECT DayOfWeek, StartLocal, EndLocal, 'Working' AS Kind
      FROM dbo.KB_ResourceAvailability WHERE TenantId = @TenantId AND ResourceId = @ResourceId
     ORDER BY DayOfWeek, StartLocal;

    SELECT ResourceClosureId, StartUtc, EndUtc, Reason
      FROM dbo.KB_ResourceClosures WHERE TenantId = @TenantId AND ResourceId = @ResourceId AND EndUtc > SYSUTCDATETIME()
     ORDER BY StartUtc;
END
