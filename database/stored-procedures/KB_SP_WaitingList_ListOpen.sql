CREATE OR ALTER PROCEDURE dbo.KB_SP_WaitingList_ListOpen
    @TenantId       INT,
    @AppointmentId  BIGINT = NULL
AS
/*  Purpose : Entries still waiting or holding an offer, in the order customers joined; all of the business's, or
              those for one session.
    Tenancy : Tenant-scoped.
    Result  : Entries (same columns as KB_SP_WaitingList_Get).
*/
BEGIN
    SET NOCOUNT ON;

    SELECT TOP (500) w.WaitingListEntryId, w.AppointmentId, w.ServiceId, s.Name AS ServiceName, w.CustomerId, c.DisplayName AS CustomerName, w.Places,
           w.PreferredFromUtc, w.PreferredToUtc, w.Status, w.Notes, w.CreatedUtc, w.OfferedUtc, w.OfferExpiresUtc, w.OfferedAppointmentId,
           w.OfferedStartUtc, w.ResultAppointmentId, w.RowVersion
      FROM dbo.KB_WaitingListEntries AS w
      JOIN dbo.KB_Customers AS c ON c.TenantId = w.TenantId AND c.CustomerId = w.CustomerId
      LEFT JOIN dbo.KB_Services AS s ON s.TenantId = w.TenantId AND s.ServiceId = w.ServiceId
     WHERE w.TenantId = @TenantId
       AND w.Status IN ('Waiting', 'Offered')
       AND (@AppointmentId IS NULL OR w.AppointmentId = @AppointmentId OR w.OfferedAppointmentId = @AppointmentId)
     ORDER BY w.CreatedUtc, w.WaitingListEntryId;
END
