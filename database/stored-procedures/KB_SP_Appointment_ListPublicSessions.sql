CREATE OR ALTER PROCEDURE dbo.KB_SP_Appointment_ListPublicSessions
    @TenantId   INT,
    @ServiceId  INT,
    @FromUtc    DATETIME2 (0),
    @ToUtc      DATETIME2 (0)
AS
/*  Purpose : Scheduled group sessions of a service that customers can join online: active (capacity-blocking,
              not a temporary hold), starting in the range, with places left.
    Tenancy : Tenant-scoped. Returns no customer data, only times, places and the session leader's name.
    Result  : AppointmentId, PublicId, StartUtc, EndUtc, Capacity, PlacesTaken, StaffName (NULL when none).
*/
BEGIN
    SET NOCOUNT ON;
    SELECT a.AppointmentId, a.PublicId, a.StartUtc, a.EndUtc, CAST(a.Capacity AS INT) AS Capacity, CAST(ISNULL(t.PlacesTaken, 0) AS INT) AS PlacesTaken,
           (SELECT TOP (1) s.DisplayName
              FROM dbo.KB_AppointmentStaff AS st
              JOIN dbo.KB_Staff AS s ON s.TenantId = st.TenantId AND s.StaffId = st.StaffId
             WHERE st.TenantId = a.TenantId AND st.AppointmentId = a.AppointmentId AND st.IsActive = 1
             ORDER BY st.AppointmentStaffId) AS StaffName
      FROM dbo.KB_Appointments AS a
      JOIN dbo.KB_AppointmentStatuses AS ss ON ss.StatusCode = a.StatusCode
      OUTER APPLY (SELECT SUM(at.Places) AS PlacesTaken
                     FROM dbo.KB_AppointmentAttendees AS at
                    WHERE at.TenantId = a.TenantId AND at.AppointmentId = a.AppointmentId AND at.CancelledUtc IS NULL) AS t
     WHERE a.TenantId = @TenantId
       AND a.StartUtc >= @FromUtc AND a.StartUtc < @ToUtc
       AND a.Capacity > 1
       AND a.HoldExpiresUtc IS NULL
       AND ss.BlocksCapacity = 1 AND ss.IsTerminal = 0
       AND EXISTS (SELECT 1 FROM dbo.KB_AppointmentServices AS sv
                    WHERE sv.TenantId = a.TenantId AND sv.AppointmentId = a.AppointmentId AND sv.ServiceId = @ServiceId)
       AND ISNULL(t.PlacesTaken, 0) < a.Capacity
     ORDER BY a.StartUtc, a.AppointmentId;
END
