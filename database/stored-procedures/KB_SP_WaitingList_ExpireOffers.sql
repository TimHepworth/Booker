CREATE OR ALTER PROCEDURE dbo.KB_SP_WaitingList_ExpireOffers
    @MaxRows  INT = 100
AS
/*  Purpose : Mark offers whose time has run out as Expired, so the places or time can go to the next customer.
    Tenancy : Platform (background job); returns TenantId with each appointment.
    Result  : The appointments whose offers expired (TenantId, AppointmentId), each once.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Expired TABLE (TenantId INT, AppointmentId BIGINT);

    UPDATE TOP (@MaxRows) dbo.KB_WaitingListEntries
       SET Status = 'Expired', ClosedUtc = SYSUTCDATETIME()
    OUTPUT inserted.TenantId, inserted.OfferedAppointmentId INTO @Expired (TenantId, AppointmentId)
     WHERE Status = 'Offered' AND OfferExpiresUtc <= SYSUTCDATETIME();

    SELECT DISTINCT TenantId, AppointmentId FROM @Expired WHERE AppointmentId IS NOT NULL;
END
