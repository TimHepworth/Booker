CREATE OR ALTER PROCEDURE dbo.KB_SP_Customer_SetSmsOptOut
    @TenantId    INT,
    @CustomerId  BIGINT
AS
/*  Purpose : The customer's number refuses SMS (they replied STOP to the provider): no more SMS to them until the
              business is told otherwise by the customer (spec §27 suppression).
    Tenancy : Tenant-scoped.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRAN;
    UPDATE dbo.KB_Customers SET SmsReminders = 0, PreferencesUpdatedUtc = SYSUTCDATETIME()
     WHERE TenantId = @TenantId AND CustomerId = @CustomerId AND SmsReminders = 1;
    IF @@ROWCOUNT > 0
    BEGIN
        UPDATE dbo.KB_NotificationQueue SET StatusCode = 'Cancelled', Reason = 'OptedOut', CompletedUtc = SYSUTCDATETIME()
         WHERE TenantId = @TenantId AND CustomerId = @CustomerId AND Channel = 'Sms' AND StatusCode = 'Pending';
        INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
        VALUES (@TenantId, NULL, 'System', 'Customer.SmsOptOut', 'Customer', CAST(@CustomerId AS VARCHAR (64)));
    END
    COMMIT;
END
