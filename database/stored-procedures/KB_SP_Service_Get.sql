CREATE OR ALTER PROCEDURE dbo.KB_SP_Service_Get
    @TenantId   INT,
    @ServiceId  INT
AS
/*  Purpose : One service with its requirements and the staff who provide it.
    Tenancy : Tenant-scoped.
    Result  : 1 service (zero rows = not in this business); 2 requirements; 3 staff ids with their price override;
              4 resources the service is limited to, with their price override (none = any resource of the type).
*/
BEGIN
    SET NOCOUNT ON;

    SELECT s.ServiceId, s.PublicId, s.ServiceCategoryId, c.Name AS CategoryName, s.Name, s.Description, s.DurationMinutes, s.PricingMode, s.PriceAmount, s.CurrencyCode, s.PreparationMinutes, s.CleanupMinutes, s.Capacity, s.ColourKey, s.IsOnlineBookable, s.IsActive, s.SortOrder, s.SourceServiceKey, s.RowVersion, 0 AS StaffCount
      FROM dbo.KB_Services AS s
      LEFT JOIN dbo.KB_ServiceCategories AS c ON c.TenantId = s.TenantId AND c.ServiceCategoryId = s.ServiceCategoryId
     WHERE s.TenantId = @TenantId AND s.ServiceId = @ServiceId;

    SELECT Ordinal, Kind, ResourceTypeId, Quantity, OffsetMinutes, DurationMinutes
      FROM dbo.KB_ServiceRequirements WHERE TenantId = @TenantId AND ServiceId = @ServiceId ORDER BY Ordinal;

    SELECT StaffId AS Id, PriceOverride FROM dbo.KB_StaffServices WHERE TenantId = @TenantId AND ServiceId = @ServiceId;

    SELECT ResourceId AS Id, PriceOverride FROM dbo.KB_ServiceResources WHERE TenantId = @TenantId AND ServiceId = @ServiceId;
END
