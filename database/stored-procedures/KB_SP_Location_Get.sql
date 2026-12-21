CREATE OR ALTER PROCEDURE dbo.KB_SP_Location_Get
    @TenantId    INT,
    @LocationId  INT
AS
/*  Purpose : One location with its opening hours and closures.
    Tenancy : Tenant-scoped.
    Result  : 1 location (zero rows = not in this business); 2 opening hours; 3 closures from today on.
*/
BEGIN
    SET NOCOUNT ON;

    SELECT l.LocationId, l.PublicId, l.Name, l.TimeZoneId, l.Phone, l.IsActive, l.SortOrder, l.RowVersion,
           a.Line1 AS AddressLine1, a.Line2 AS AddressLine2, a.City, a.Region, a.PostalCode, a.CountryCode
      FROM dbo.KB_Locations AS l
      LEFT JOIN dbo.KB_Addresses AS a ON a.TenantId = l.TenantId AND a.AddressId = l.AddressId
     WHERE l.TenantId = @TenantId AND l.LocationId = @LocationId;

    SELECT DayOfWeek, OpensLocal AS StartLocal, ClosesLocal AS EndLocal, 'Working' AS Kind
      FROM dbo.KB_LocationWorkingHours
     WHERE TenantId = @TenantId AND LocationId = @LocationId
     ORDER BY DayOfWeek, OpensLocal;

    SELECT LocationClosureId, StartDate, EndDate, Reason
      FROM dbo.KB_LocationClosures
     WHERE TenantId = @TenantId AND LocationId = @LocationId AND EndDate >= CAST(SYSUTCDATETIME() AS DATE)
     ORDER BY StartDate;
END
