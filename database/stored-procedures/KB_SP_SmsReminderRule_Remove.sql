CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsReminderRule_Remove
    @TenantId           INT,
    @SmsReminderRuleId  INT,
    @ActorUserId        BIGINT
AS
/*  Purpose : Switches a reminder lead time off. Its reminders not yet sent are cancelled; sent ones stay in history.
    Tenancy : Tenant-scoped.
    Errors  : 50404 not found.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRAN;
    UPDATE dbo.KB_SmsReminderRules SET IsActive = 0 WHERE TenantId = @TenantId AND SmsReminderRuleId = @SmsReminderRuleId AND IsActive = 1;
    IF @@ROWCOUNT = 0
        THROW 50404, N'Reminder rule not found.', 1;
    UPDATE dbo.KB_NotificationQueue SET StatusCode = 'Cancelled', Reason = 'RuleRemoved', CompletedUtc = SYSUTCDATETIME()
     WHERE TenantId = @TenantId AND SmsReminderRuleId = @SmsReminderRuleId AND StatusCode = 'Pending';
    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, 'User', 'Sms.ReminderRemoved', 'SmsReminderRule', CAST(@SmsReminderRuleId AS VARCHAR (64)));
    COMMIT;
END
