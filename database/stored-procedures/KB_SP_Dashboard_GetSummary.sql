CREATE OR ALTER PROCEDURE dbo.KB_SP_Dashboard_GetSummary
    @TenantId      INT,
    @DayStartUtc   DATETIME2 (0),
    @DayEndUtc     DATETIME2 (0),
    @NowUtc        DATETIME2 (0),
    @IsoDayOfWeek  TINYINT,
    @UpcomingDays  INT = 7,
    @ListSize      INT = 25
AS
/*  Purpose : Everything the business dashboard shows (spec §33), calculated from the business's own data only.
              @DayStartUtc and @DayEndUtc are the business's local day in UTC (worked out by the application from
              the business's time zone, so the day is right across daylight-saving changes) and @IsoDayOfWeek is
              that local day (Monday = 1). Expired temporary reservations and cancelled appointments are not
              counted as bookings. Staff utilisation is worked out by the application from result sets 5 to 7,
              because the weekly availability is in local time.
    Tenancy : Tenant-scoped.
    Result  : 1 counters; 2 today's appointments; 3 pending confirmations; 4 active staff; 5 their availability on
              this weekday; 6 time off overlapping today; 7 staff bookings today; 8 recent booking activity.
*/
BEGIN
    SET NOCOUNT ON;

    DECLARE @UpcomingEnd DATETIME2 (0) = DATEADD(DAY, @UpcomingDays, @DayEndUtc);
    DECLARE @WeekAgo DATETIME2 (0) = DATEADD(DAY, -7, @NowUtc);

    -- Appointments that count as bookings: not cancelled and not an unconfirmed temporary hold.
    SELECT a.AppointmentId, a.StartUtc, a.EndUtc, a.StatusCode, s.IsTerminal
      INTO #Booked
      FROM dbo.KB_Appointments AS a
      JOIN dbo.KB_AppointmentStatuses AS s ON s.StatusCode = a.StatusCode
     WHERE a.TenantId = @TenantId AND a.StartUtc >= @DayStartUtc AND a.StartUtc < @UpcomingEnd
       AND s.IsCancellation = 0 AND a.StatusCode <> 'Reserved';

    SELECT
        (SELECT COUNT(*) FROM #Booked WHERE StartUtc < @DayEndUtc) AS TodayCount,
        (SELECT COUNT(*) FROM #Booked WHERE StartUtc < @DayEndUtc AND StartUtc >= @NowUtc AND IsTerminal = 0) AS TodayRemaining,
        (SELECT COUNT(*) FROM #Booked WHERE StartUtc < @DayEndUtc AND StatusCode = 'Completed') AS TodayCompleted,
        (SELECT COUNT(*) FROM #Booked WHERE StartUtc >= @DayEndUtc) AS UpcomingCount,
        (SELECT COUNT(*) FROM dbo.KB_Appointments
          WHERE TenantId = @TenantId AND StatusCode = 'Pending' AND EndUtc > @NowUtc) AS PendingCount,
        (SELECT COUNT(*) FROM dbo.KB_Appointments
          WHERE TenantId = @TenantId AND StatusCode = 'Cancelled' AND StartUtc >= @DayStartUtc AND StartUtc < @DayEndUtc) AS CancelledToday,
        (SELECT COUNT(DISTINCT h.AppointmentId) FROM dbo.KB_AppointmentStatusHistory AS h
          WHERE h.TenantId = @TenantId AND h.ToStatusCode = 'Cancelled' AND h.ChangedUtc >= @WeekAgo) AS CancelledLast7Days,
        (SELECT COUNT(*) FROM dbo.KB_Appointments
          WHERE TenantId = @TenantId AND CreatedUtc >= @WeekAgo AND StatusCode NOT IN ('Reserved', 'Cancelled')) AS BookedLast7Days;

    -- 2 Today's appointments, in time order.
    SELECT TOP (@ListSize) a.AppointmentId, a.BookingReference, a.StartUtc, a.EndUtc, a.StatusCode, a.Title, a.Source,
           c.DisplayName AS CustomerName, sv.ServiceName, st.StaffNames, ISNULL(p.Places, 0) AS PlacesTaken, a.Capacity
      FROM #Booked AS b
      JOIN dbo.KB_Appointments AS a ON a.TenantId = @TenantId AND a.AppointmentId = b.AppointmentId
      OUTER APPLY (SELECT TOP (1) t.CustomerId FROM dbo.KB_AppointmentAttendees AS t
                    WHERE t.TenantId = a.TenantId AND t.AppointmentId = a.AppointmentId AND t.CancelledUtc IS NULL
                    ORDER BY t.IsPrimary DESC, t.AppointmentAttendeeId) AS pc
      LEFT JOIN dbo.KB_Customers AS c ON c.TenantId = a.TenantId AND c.CustomerId = pc.CustomerId
      OUTER APPLY (SELECT SUM(t.Places) AS Places FROM dbo.KB_AppointmentAttendees AS t
                    WHERE t.TenantId = a.TenantId AND t.AppointmentId = a.AppointmentId AND t.CancelledUtc IS NULL) AS p
      OUTER APPLY (SELECT TOP (1) x.ServiceName FROM dbo.KB_AppointmentServices AS x
                    WHERE x.TenantId = a.TenantId AND x.AppointmentId = a.AppointmentId ORDER BY x.SequenceNo) AS sv
      OUTER APPLY (SELECT STRING_AGG(f.DisplayName, N', ') WITHIN GROUP (ORDER BY f.SortOrder, f.DisplayName) AS StaffNames
                     FROM (SELECT DISTINCT y.StaffId FROM dbo.KB_AppointmentStaff AS y
                            WHERE y.TenantId = a.TenantId AND y.AppointmentId = a.AppointmentId AND y.IsActive = 1) AS z
                     JOIN dbo.KB_Staff AS f ON f.TenantId = a.TenantId AND f.StaffId = z.StaffId) AS st
     WHERE b.StartUtc < @DayEndUtc
     ORDER BY a.StartUtc, a.AppointmentId;

    -- 3 Pending confirmations that have not yet finished, soonest first.
    SELECT TOP (@ListSize) a.AppointmentId, a.BookingReference, a.StartUtc, a.EndUtc, a.Source, a.Title, a.RowVersion,
           c.DisplayName AS CustomerName, sv.ServiceName
      FROM dbo.KB_Appointments AS a
      OUTER APPLY (SELECT TOP (1) t.CustomerId FROM dbo.KB_AppointmentAttendees AS t
                    WHERE t.TenantId = a.TenantId AND t.AppointmentId = a.AppointmentId AND t.CancelledUtc IS NULL
                    ORDER BY t.IsPrimary DESC, t.AppointmentAttendeeId) AS pc
      LEFT JOIN dbo.KB_Customers AS c ON c.TenantId = a.TenantId AND c.CustomerId = pc.CustomerId
      OUTER APPLY (SELECT TOP (1) x.ServiceName FROM dbo.KB_AppointmentServices AS x
                    WHERE x.TenantId = a.TenantId AND x.AppointmentId = a.AppointmentId ORDER BY x.SequenceNo) AS sv
     WHERE a.TenantId = @TenantId AND a.StatusCode = 'Pending' AND a.EndUtc > @NowUtc
     ORDER BY a.StartUtc, a.AppointmentId;

    -- 4 Active staff.
    SELECT StaffId, DisplayName, IsBookable
      FROM dbo.KB_Staff
     WHERE TenantId = @TenantId AND IsActive = 1
     ORDER BY SortOrder, DisplayName;

    -- 5 Their weekly availability on this weekday (local times).
    SELECT v.StaffId, v.StartLocal, v.EndLocal, v.Kind
      FROM dbo.KB_StaffAvailability AS v
      JOIN dbo.KB_Staff AS f ON f.TenantId = v.TenantId AND f.StaffId = v.StaffId AND f.IsActive = 1
     WHERE v.TenantId = @TenantId AND v.DayOfWeek = @IsoDayOfWeek;

    -- 6 Time off that overlaps today.
    SELECT o.StaffId, o.StartUtc, o.EndUtc
      FROM dbo.KB_StaffTimeOff AS o
     WHERE o.TenantId = @TenantId AND o.StartUtc < @DayEndUtc AND o.EndUtc > @DayStartUtc;

    -- 7 Staff bookings today (the service time, without preparation and clean-up).
    SELECT x.StaffId, x.AppointmentId, x.StartUtc, x.EndUtc
      FROM #Booked AS b
      JOIN dbo.KB_AppointmentStaff AS x ON x.TenantId = @TenantId AND x.AppointmentId = b.AppointmentId AND x.IsActive = 1
     WHERE b.StartUtc < @DayEndUtc;

    -- 8 Recent booking activity: the newest status changes, including new bookings.
    SELECT TOP (10) h.AppointmentStatusHistoryId, h.AppointmentId, h.FromStatusCode, h.ToStatusCode, h.ChangedUtc,
           a.BookingReference, a.StartUtc, a.Source, c.DisplayName AS CustomerName
      FROM dbo.KB_AppointmentStatusHistory AS h
      JOIN dbo.KB_Appointments AS a ON a.TenantId = h.TenantId AND a.AppointmentId = h.AppointmentId
      OUTER APPLY (SELECT TOP (1) t.CustomerId FROM dbo.KB_AppointmentAttendees AS t
                    WHERE t.TenantId = a.TenantId AND t.AppointmentId = a.AppointmentId
                    ORDER BY t.IsPrimary DESC, t.AppointmentAttendeeId) AS pc
      LEFT JOIN dbo.KB_Customers AS c ON c.TenantId = a.TenantId AND c.CustomerId = pc.CustomerId
     WHERE h.TenantId = @TenantId AND h.ToStatusCode <> 'Reserved'
     ORDER BY h.ChangedUtc DESC, h.AppointmentStatusHistoryId DESC;
END
