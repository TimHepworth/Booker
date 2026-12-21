CREATE OR ALTER PROCEDURE dbo.KB_SP_Appointment_Get
    @TenantId       INT,
    @AppointmentId  BIGINT
AS
/*  Purpose : One appointment with its services, allocations, attendees and status history.
    Tenancy : Tenant-scoped.
    Result  : 1 appointment (zero rows = not in this business); 2 services; 3 staff allocations;
              4 resource allocations; 5 attendees (including cancelled places); 6 status history.
*/
BEGIN
    SET NOCOUNT ON;

    SELECT a.AppointmentId, a.PublicId, a.BookingReference, a.LocationId, a.AddressId, a.StartUtc, a.EndUtc, a.TimeZoneId,
           a.StatusCode, a.SubStatusCode, a.Capacity, a.PriceAmount, a.CurrencyCode, a.DepositAmount, a.HoldExpiresUtc, a.Source,
           a.Title, a.InternalNotes, a.CreatedUtc, a.CreatedByUserId, a.RowVersion, a.RecurrenceRuleId, a.OccurrenceLocalDate
      FROM dbo.KB_Appointments AS a
     WHERE a.TenantId = @TenantId AND a.AppointmentId = @AppointmentId;

    SELECT SequenceNo, ServiceId, ServiceName, StartOffsetMinutes, DurationMinutes, PreparationMinutes, CleanupMinutes, PricingMode, PriceAmount
      FROM dbo.KB_AppointmentServices WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId ORDER BY SequenceNo;

    SELECT x.StaffId AS OwnerId, s.DisplayName AS OwnerName, x.SequenceNo, CAST(1 AS SMALLINT) AS Quantity, x.StartUtc, x.EndUtc,
           x.BlockStartUtc, x.BlockEndUtc, x.IsActive
      FROM dbo.KB_AppointmentStaff AS x
      JOIN dbo.KB_Staff AS s ON s.TenantId = x.TenantId AND s.StaffId = x.StaffId
     WHERE x.TenantId = @TenantId AND x.AppointmentId = @AppointmentId ORDER BY x.SequenceNo, x.StartUtc, x.StaffId;

    SELECT x.ResourceId AS OwnerId, r.Name AS OwnerName, x.SequenceNo, x.Quantity, x.StartUtc, x.EndUtc,
           x.BlockStartUtc, x.BlockEndUtc, x.IsActive
      FROM dbo.KB_AppointmentResources AS x
      JOIN dbo.KB_Resources AS r ON r.TenantId = x.TenantId AND r.ResourceId = x.ResourceId
     WHERE x.TenantId = @TenantId AND x.AppointmentId = @AppointmentId ORDER BY x.SequenceNo, x.StartUtc, x.ResourceId;

    SELECT t.AppointmentAttendeeId, t.CustomerId, c.DisplayName AS CustomerName, t.ServiceRecipientId, t.IsPrimary, t.Places,
           t.AttendanceStatus, t.BookedUtc, t.CancelledUtc, t.CustomerPackageId
      FROM dbo.KB_AppointmentAttendees AS t
      JOIN dbo.KB_Customers AS c ON c.TenantId = t.TenantId AND c.CustomerId = t.CustomerId
     WHERE t.TenantId = @TenantId AND t.AppointmentId = @AppointmentId ORDER BY t.IsPrimary DESC, t.AppointmentAttendeeId;

    SELECT FromStatusCode, ToStatusCode, SubStatusCode, Reason, ChangedUtc, ChangedByUserId
      FROM dbo.KB_AppointmentStatusHistory WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId
     ORDER BY AppointmentStatusHistoryId;
END
