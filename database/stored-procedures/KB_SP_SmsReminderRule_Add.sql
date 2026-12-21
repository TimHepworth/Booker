CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsReminderRule_Add
    @TenantId     INT,
    @LeadMinutes  INT,
    @ActorUserId  BIGINT
AS
/*  Purpose : Adds a reminder lead time (30 minutes to 7 days; at most five). Adding one that exists switches it on.
    Tenancy : Tenant-scoped.
    Errors  : 50400 Sms.LeadInvalid, Sms.TooManyReminders.
    Result  : SmsReminderRuleId.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @LeadMinutes IS NULL OR @LeadMinutes < 30 OR @LeadMinutes > 10080
        THROW 50400, N'Sms.LeadInvalid', 1;

    BEGIN TRAN;
    DECLARE @Id INT = (SELECT SmsReminderRuleId FROM dbo.KB_SmsReminderRules WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = @TenantId AND LeadMinutes = @LeadMinutes);
    IF @Id IS NULL
    BEGIN
        IF (SELECT COUNT(*) FROM dbo.KB_SmsReminderRules WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = @TenantId AND IsActive = 1) >= 5
            THROW 50400, N'Sms.TooManyReminders', 1;
        INSERT dbo.KB_SmsReminderRules (TenantId, LeadMinutes) VALUES (@TenantId, @LeadMinutes);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM dbo.KB_SmsReminderRules WHERE TenantId = @TenantId AND SmsReminderRuleId = @Id AND IsActive = 1)
           AND (SELECT COUNT(*) FROM dbo.KB_SmsReminderRules WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = @TenantId AND IsActive = 1) >= 5
            THROW 50400, N'Sms.TooManyReminders', 1;
        UPDATE dbo.KB_SmsReminderRules SET IsActive = 1 WHERE TenantId = @TenantId AND SmsReminderRuleId = @Id;
    END

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, 'User', 'Sms.ReminderAdded', 'SmsReminderRule', CAST(@Id AS VARCHAR (64)));
    COMMIT;
    SELECT @Id AS SmsReminderRuleId;
END
