CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsSettings_Save
    @TenantId              INT,
    @RemindersEnabled      BIT,
    @ConfirmationsEnabled  BIT,
    @CancellationsEnabled  BIT,
    @ReschedulesEnabled    BIT,
    @SenderId              VARCHAR (11) = NULL,
    @ActorUserId           BIGINT
AS
/*  Purpose : Which SMS messages the business sends to its customers, and the optional alphanumeric sender id
              (3–11 letters, digits or spaces, at least one letter). Audited.
    Tenancy : Tenant-scoped.
    Errors  : 50400 Sms.SenderIdInvalid; 50404 no settings.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET @SenderId = NULLIF(LTRIM(RTRIM(@SenderId)), '');
    IF @SenderId IS NOT NULL AND (LEN(@SenderId) < 3 OR @SenderId LIKE '%[^A-Za-z0-9 ]%' OR @SenderId NOT LIKE '%[A-Za-z]%')
        THROW 50400, N'Sms.SenderIdInvalid', 1;

    BEGIN TRAN;
    UPDATE dbo.KB_SmsSettings
       SET RemindersEnabled = @RemindersEnabled, ConfirmationsEnabled = @ConfirmationsEnabled, CancellationsEnabled = @CancellationsEnabled,
           ReschedulesEnabled = @ReschedulesEnabled, SenderId = @SenderId, ModifiedUtc = SYSUTCDATETIME(), ModifiedByUserId = @ActorUserId
     WHERE TenantId = @TenantId;
    IF @@ROWCOUNT = 0
        THROW 50404, N'SMS settings not found.', 1;
    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, 'User', 'Sms.SettingsChanged', 'SmsSettings', CAST(@TenantId AS VARCHAR (64)));
    COMMIT;
END
