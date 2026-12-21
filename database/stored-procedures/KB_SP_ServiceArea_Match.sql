CREATE OR ALTER PROCEDURE dbo.KB_SP_ServiceArea_Match
    @TenantId   INT,
    @AddressId  BIGINT
AS
/*  Purpose : The active service area an address is in: the one with the longest postal-code prefix that the
              address's postal code (upper case, without spaces) starts with. Ties go to the lowest area id.
    Tenancy : Tenant-scoped.
    Result  : 1 the area (zero rows = no area covers the address); 2 the staff who cover it (StaffId).
*/
BEGIN
    SET NOCOUNT ON;

    DECLARE @Postcode VARCHAR (20) = (SELECT UPPER(REPLACE(PostalCode, N' ', N'')) FROM dbo.KB_Addresses
                                        WHERE TenantId = @TenantId AND AddressId = @AddressId);

    DECLARE @AreaId INT = (
        SELECT TOP (1) a.ServiceAreaId
          FROM dbo.KB_ServiceAreas AS a
          JOIN dbo.KB_ServiceAreaPostcodes AS p ON p.TenantId = a.TenantId AND p.ServiceAreaId = a.ServiceAreaId
         WHERE a.TenantId = @TenantId AND a.IsActive = 1 AND @Postcode LIKE p.Prefix + '%'
         ORDER BY LEN(p.Prefix) DESC, a.ServiceAreaId);

    SELECT ServiceAreaId, Name, TravelMinutes FROM dbo.KB_ServiceAreas WHERE TenantId = @TenantId AND ServiceAreaId = @AreaId;

    SELECT StaffId FROM dbo.KB_StaffServiceAreas WHERE TenantId = @TenantId AND ServiceAreaId = @AreaId ORDER BY StaffId;
END
