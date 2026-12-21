CREATE OR ALTER PROCEDURE dbo.KB_SP_Availability_GetContext
    @TenantId     INT,
    @FromUtc      DATETIME2 (0),
    @ToUtc        DATETIME2 (0),
    @StaffIds     dbo.KB_TT_IdList READONLY,
    @ResourceIds  dbo.KB_TT_IdList READONLY
AS
/*  Purpose : Everything availability needs for a date range in one round trip (ARCHITECTURE §7.7): the
              candidate staff and resources with their weekly hours, time off and closures, every location's
              opening hours and closures, and the active allocations already held. Slot calculation happens in
              C# because it needs time-zone rules. Advisory only: KB_SP_Appointment_CheckConflicts is authoritative.
    Tenancy : Tenant-scoped. Ids of another business are ignored (they return nothing).
    Result  : 1 staff; 2 staff weekly hours and breaks; 3 staff locations; 4 staff time off;
              5 resources; 6 resource weekly availability; 7 resource closures;
              8 locations; 9 location opening hours; 10 location closures;
              11 staff allocations; 12 resource allocations.
*/
BEGIN
    SET NOCOUNT ON;

    DECLARE @Now DATETIME2 (0) = SYSUTCDATETIME();
    DECLARE @MaxBlockMinutes INT = 2880;
    DECLARE @FromDate DATE = DATEADD (DAY, -1, CAST(@FromUtc AS DATE)), @ToDate DATE = DATEADD (DAY, 1, CAST(@ToUtc AS DATE));

    SELECT s.StaffId, s.DisplayName, s.IsBookable, s.IsActive, s.SortOrder
      FROM dbo.KB_Staff AS s JOIN @StaffIds AS i ON i.Id = s.StaffId
     WHERE s.TenantId = @TenantId;

    SELECT a.StaffId, a.LocationId, a.DayOfWeek, a.StartLocal, a.EndLocal, a.Kind
      FROM dbo.KB_StaffAvailability AS a JOIN @StaffIds AS i ON i.Id = a.StaffId
     WHERE a.TenantId = @TenantId;

    SELECT l.StaffId, l.LocationId
      FROM dbo.KB_StaffLocations AS l JOIN @StaffIds AS i ON i.Id = l.StaffId
     WHERE l.TenantId = @TenantId;

    SELECT t.StaffId, t.StartUtc, t.EndUtc
      FROM dbo.KB_StaffTimeOff AS t JOIN @StaffIds AS i ON i.Id = t.StaffId
     WHERE t.TenantId = @TenantId AND t.StartUtc < @ToUtc AND t.EndUtc > @FromUtc;

    SELECT r.ResourceId, r.Name, r.ResourceTypeId, r.LocationId, r.Capacity, t.IsPooled, r.IsBookable, r.IsActive, r.SortOrder
      FROM dbo.KB_Resources AS r JOIN @ResourceIds AS i ON i.Id = r.ResourceId
      JOIN dbo.KB_ResourceTypes AS t ON t.TenantId = r.TenantId AND t.ResourceTypeId = r.ResourceTypeId
     WHERE r.TenantId = @TenantId;

    SELECT a.ResourceId, a.DayOfWeek, a.StartLocal, a.EndLocal, 'Working' AS Kind
      FROM dbo.KB_ResourceAvailability AS a JOIN @ResourceIds AS i ON i.Id = a.ResourceId
     WHERE a.TenantId = @TenantId;

    SELECT c.ResourceId, c.StartUtc, c.EndUtc
      FROM dbo.KB_ResourceClosures AS c JOIN @ResourceIds AS i ON i.Id = c.ResourceId
     WHERE c.TenantId = @TenantId AND c.StartUtc < @ToUtc AND c.EndUtc > @FromUtc;

    SELECT LocationId, TimeZoneId, IsActive FROM dbo.KB_Locations WHERE TenantId = @TenantId;

    SELECT LocationId, DayOfWeek, OpensLocal AS StartLocal, ClosesLocal AS EndLocal, 'Working' AS Kind
      FROM dbo.KB_LocationWorkingHours WHERE TenantId = @TenantId;

    SELECT LocationId, StartDate, EndDate
      FROM dbo.KB_LocationClosures WHERE TenantId = @TenantId AND StartDate <= @ToDate AND EndDate >= @FromDate;

    SELECT a.StaffId AS OwnerId, a.AppointmentId, CAST(1 AS SMALLINT) AS Quantity, a.BlockStartUtc, a.BlockEndUtc
      FROM dbo.KB_AppointmentStaff AS a JOIN @StaffIds AS i ON i.Id = a.StaffId
     WHERE a.TenantId = @TenantId AND a.IsActive = 1 AND (a.HoldExpiresUtc IS NULL OR a.HoldExpiresUtc > @Now)
       AND a.BlockStartUtc >= DATEADD (MINUTE, -@MaxBlockMinutes, @FromUtc) AND a.BlockStartUtc < @ToUtc AND a.BlockEndUtc > @FromUtc;

    SELECT a.ResourceId AS OwnerId, a.AppointmentId, a.Quantity, a.BlockStartUtc, a.BlockEndUtc
      FROM dbo.KB_AppointmentResources AS a JOIN @ResourceIds AS i ON i.Id = a.ResourceId
     WHERE a.TenantId = @TenantId AND a.IsActive = 1 AND (a.HoldExpiresUtc IS NULL OR a.HoldExpiresUtc > @Now)
       AND a.BlockStartUtc >= DATEADD (MINUTE, -@MaxBlockMinutes, @FromUtc) AND a.BlockStartUtc < @ToUtc AND a.BlockEndUtc > @FromUtc;
END
