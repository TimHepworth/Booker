CREATE OR ALTER PROCEDURE dbo.KB_SP_Service_List
    @TenantId         INT,
    @IncludeInactive  BIT = 0
AS
/*  Purpose : The business's services with their category, and how many staff provide each.
    Tenancy : Tenant-scoped.
*/
BEGIN
    SET NOCOUNT ON;

    SELECT s.ServiceId, s.PublicId, s.ServiceCategoryId, c.Name AS CategoryName, s.Name, s.Description, s.DurationMinutes, s.PricingMode, s.PriceAmount, s.CurrencyCode, s.PreparationMinutes, s.CleanupMinutes, s.Capacity, s.ColourKey, s.IsOnlineBookable, s.IsActive, s.SortOrder, s.SourceServiceKey, s.RowVersion,
           (SELECT COUNT(*) FROM dbo.KB_StaffServices AS ss WHERE ss.TenantId = s.TenantId AND ss.ServiceId = s.ServiceId) AS StaffCount
      FROM dbo.KB_Services AS s
      LEFT JOIN dbo.KB_ServiceCategories AS c ON c.TenantId = s.TenantId AND c.ServiceCategoryId = s.ServiceCategoryId
     WHERE s.TenantId = @TenantId AND (@IncludeInactive = 1 OR s.IsActive = 1)
     ORDER BY c.SortOrder, s.SortOrder, s.Name;
END
