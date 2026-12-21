CREATE OR ALTER PROCEDURE dbo.KB_SP_Appointment_ListForDiary
    @TenantId    INT,
    @FromUtc     DATETIME2 (0),
    @ToUtc       DATETIME2 (0),
    @LocationId  INT = NULL
AS
/*  Purpose : The appointments the diary shows for its visible range (spec §14: load only the visible range).
              An appointment is listed when it overlaps [@FromUtc, @ToUtc). Appointments are at most 24 hours long
              (CK_KB_Appointments_Span), so the start-time index bounds the scan. Expired temporary reservations
              are left out. With @LocationId, appointments at that location and at customers' premises (no
              location) are listed.
    Tenancy : Tenant-scoped.
    Result  : 1 appointments, with the primary customer, the first service and its colour, the number of places
              taken and the number of services; 2 staff allocations; 3 resource allocations.
*/
BEGIN
    SET NOCOUNT ON;

    DECLARE @Now DATETIME2 (0) = SYSUTCDATETIME();
    DECLARE @Earliest DATETIME2 (0) = DATEADD (MINUTE, -1440, @FromUtc);

    SELECT a.TenantId, a.AppointmentId
      INTO #Visible
      FROM dbo.KB_Appointments AS a
     WHERE a.TenantId = @TenantId
       AND a.StartUtc >= @Earliest AND a.StartUtc < @ToUtc AND a.EndUtc > @FromUtc
       AND (@LocationId IS NULL OR a.LocationId = @LocationId OR a.LocationId IS NULL)
       AND (a.HoldExpiresUtc IS NULL OR a.HoldExpiresUtc > @Now);

    SELECT a.AppointmentId, a.BookingReference, a.LocationId, a.StartUtc, a.EndUtc, a.StatusCode, a.SubStatusCode, a.Capacity,
           a.PriceAmount, a.CurrencyCode, a.Title, a.RowVersion, a.RecurrenceRuleId,
           c.DisplayName AS CustomerName,
           ISNULL(p.Places, 0) AS PlacesTaken,
           s.ServiceId, s.ServiceName, ISNULL(sv.ColourKey, 'blue') AS ColourKey, ISNULL(n.ServiceCount, 0) AS ServiceCount
      FROM #Visible AS v
      JOIN dbo.KB_Appointments AS a ON a.TenantId = v.TenantId AND a.AppointmentId = v.AppointmentId
      OUTER APPLY (SELECT TOP (1) t.CustomerId
                     FROM dbo.KB_AppointmentAttendees AS t
                    WHERE t.TenantId = a.TenantId AND t.AppointmentId = a.AppointmentId AND t.CancelledUtc IS NULL
                    ORDER BY t.IsPrimary DESC, t.AppointmentAttendeeId) AS pc
      LEFT JOIN dbo.KB_Customers AS c ON c.TenantId = a.TenantId AND c.CustomerId = pc.CustomerId
      OUTER APPLY (SELECT SUM(t.Places) AS Places
                     FROM dbo.KB_AppointmentAttendees AS t
                    WHERE t.TenantId = a.TenantId AND t.AppointmentId = a.AppointmentId AND t.CancelledUtc IS NULL) AS p
      OUTER APPLY (SELECT TOP (1) x.ServiceId, x.ServiceName
                     FROM dbo.KB_AppointmentServices AS x
                    WHERE x.TenantId = a.TenantId AND x.AppointmentId = a.AppointmentId
                    ORDER BY x.SequenceNo) AS s
      LEFT JOIN dbo.KB_Services AS sv ON sv.TenantId = a.TenantId AND sv.ServiceId = s.ServiceId
      OUTER APPLY (SELECT COUNT(*) AS ServiceCount
                     FROM dbo.KB_AppointmentServices AS x
                    WHERE x.TenantId = a.TenantId AND x.AppointmentId = a.AppointmentId) AS n
     ORDER BY a.StartUtc, a.AppointmentId;

    SELECT x.AppointmentId, x.StaffId AS OwnerId, x.StartUtc, x.EndUtc, x.BlockStartUtc, x.BlockEndUtc
      FROM #Visible AS v
      JOIN dbo.KB_AppointmentStaff AS x ON x.TenantId = v.TenantId AND x.AppointmentId = v.AppointmentId
     ORDER BY x.AppointmentId, x.SequenceNo, x.StaffId;

    SELECT x.AppointmentId, x.ResourceId AS OwnerId, x.StartUtc, x.EndUtc, x.BlockStartUtc, x.BlockEndUtc
      FROM #Visible AS v
      JOIN dbo.KB_AppointmentResources AS x ON x.TenantId = v.TenantId AND x.AppointmentId = v.AppointmentId
     ORDER BY x.AppointmentId, x.SequenceNo, x.ResourceId;
END
