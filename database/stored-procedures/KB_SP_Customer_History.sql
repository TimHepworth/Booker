CREATE OR ALTER PROCEDURE dbo.KB_SP_Customer_History
    @TenantId    INT,
    @CustomerId  BIGINT,
    @MaxRows     INT = 50
AS
/*  Purpose : The customer's record history from the audit log (created, updated, archived, restored), newest first.
              Appointment history joins this list when appointments exist (Phase 4).
    Tenancy : Tenant-scoped. Returns nothing for a customer of another business.
*/
BEGIN
    SET NOCOUNT ON;

    SET @MaxRows = CASE WHEN @MaxRows BETWEEN 1 AND 200 THEN @MaxRows ELSE 50 END;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_Customers WHERE TenantId = @TenantId AND CustomerId = @CustomerId)
        RETURN;

    SELECT TOP (@MaxRows) l.AuditLogId, l.Action, l.CreatedUtc, u.DisplayName AS ActorName
      FROM dbo.KB_AuditLogs AS l
      LEFT JOIN dbo.KB_Users AS u ON u.UserId = l.ActorUserId
     WHERE l.TenantId = @TenantId AND l.EntityType = 'Customer' AND l.EntityId = CAST(@CustomerId AS VARCHAR (64))
     ORDER BY l.CreatedUtc DESC, l.AuditLogId DESC;
END
