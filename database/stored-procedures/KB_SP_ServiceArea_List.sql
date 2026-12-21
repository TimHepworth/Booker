CREATE OR ALTER PROCEDURE dbo.KB_SP_ServiceArea_List
    @TenantId  INT
AS
/*  Purpose : The business's service areas with their postal-code prefixes and the staff who cover them.
    Tenancy : Tenant-scoped.
    Result  : 1 areas; 2 prefixes (ServiceAreaId, Prefix); 3 staff (ServiceAreaId, StaffId).
*/
BEGIN
    SET NOCOUNT ON;

    SELECT ServiceAreaId, Name, TravelMinutes, IsActive, RowVersion
      FROM dbo.KB_ServiceAreas WHERE TenantId = @TenantId ORDER BY IsActive DESC, Name, ServiceAreaId;

    SELECT ServiceAreaId, Prefix FROM dbo.KB_ServiceAreaPostcodes WHERE TenantId = @TenantId ORDER BY ServiceAreaId, Prefix;

    SELECT ServiceAreaId, StaffId FROM dbo.KB_StaffServiceAreas WHERE TenantId = @TenantId ORDER BY ServiceAreaId, StaffId;
END
