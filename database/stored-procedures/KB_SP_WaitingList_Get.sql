CREATE OR ALTER PROCEDURE dbo.KB_SP_WaitingList_Get
    @TenantId            INT,
    @WaitingListEntryId  BIGINT
AS
/*  Purpose : One waiting-list entry.
    Tenancy : Tenant-scoped.
    Result  : The entry (zero rows = not in this business).
*/
BEGIN
    SET NOCOUNT ON;

    SELECT w.WaitingListEntryId, w.AppointmentId, w.ServiceId, s.Name AS ServiceName, w.CustomerId, c.DisplayName AS CustomerName, w.Places,
           w.PreferredFromUtc, w.PreferredToUtc, w.Status, w.Notes, w.CreatedUtc, w.OfferedUtc, w.OfferExpiresUtc, w.OfferedAppointmentId,
           w.OfferedStartUtc, w.ResultAppointmentId, w.RowVersion
      FROM dbo.KB_WaitingListEntries AS w
      JOIN dbo.KB_Customers AS c ON c.TenantId = w.TenantId AND c.CustomerId = w.CustomerId
      LEFT JOIN dbo.KB_Services AS s ON s.TenantId = w.TenantId AND s.ServiceId = w.ServiceId
     WHERE w.TenantId = @TenantId AND w.WaitingListEntryId = @WaitingListEntryId;
END
