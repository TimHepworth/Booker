CREATE OR ALTER PROCEDURE dbo.KB_SP_Staff_Get
    @TenantId  INT,
    @StaffId   INT
AS
/*  Purpose : One staff member with weekly hours and breaks, upcoming time off, services and locations.
    Tenancy : Tenant-scoped.
    Result  : 1 staff (zero rows = not in this business); 2 weekly intervals; 3 time off ending after now;
              4 service ids; 5 location ids.
*/
BEGIN
    SET NOCOUNT ON;

    SELECT StaffId, PublicId, UserId, DisplayName, Email, Phone, ColourKey, IsBookable, IsActive, SortOrder, RowVersion
      FROM dbo.KB_Staff WHERE TenantId = @TenantId AND StaffId = @StaffId;

    SELECT DayOfWeek, StartLocal, EndLocal, Kind
      FROM dbo.KB_StaffAvailability WHERE TenantId = @TenantId AND StaffId = @StaffId
     ORDER BY DayOfWeek, StartLocal;

    SELECT StaffTimeOffId, StartUtc, EndUtc, Kind, Note
      FROM dbo.KB_StaffTimeOff WHERE TenantId = @TenantId AND StaffId = @StaffId AND EndUtc > SYSUTCDATETIME()
     ORDER BY StartUtc;

    SELECT ServiceId AS Id FROM dbo.KB_StaffServices WHERE TenantId = @TenantId AND StaffId = @StaffId;

    SELECT LocationId AS Id FROM dbo.KB_StaffLocations WHERE TenantId = @TenantId AND StaffId = @StaffId;
END
