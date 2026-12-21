CREATE OR ALTER PROCEDURE dbo.KB_SP_Location_List
    @TenantId         INT,
    @IncludeInactive  BIT = 0
AS
/*  Purpose : The business's locations with their address.
    Tenancy : Tenant-scoped.
*/
BEGIN
    SET NOCOUNT ON;

    SELECT l.LocationId, l.PublicId, l.Name, l.TimeZoneId, l.Phone, l.IsActive, l.SortOrder, l.RowVersion,
           a.Line1 AS AddressLine1, a.Line2 AS AddressLine2, a.City, a.Region, a.PostalCode, a.CountryCode
      FROM dbo.KB_Locations AS l
      LEFT JOIN dbo.KB_Addresses AS a ON a.TenantId = l.TenantId AND a.AddressId = l.AddressId
     WHERE l.TenantId = @TenantId AND (@IncludeInactive = 1 OR l.IsActive = 1)
     ORDER BY l.SortOrder, l.Name;
END
