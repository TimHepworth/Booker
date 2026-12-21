CREATE OR ALTER PROCEDURE dbo.KB_SP_NotificationTemplate_Save
    @TenantId     INT,
    @Kind         VARCHAR (30),
    @Culture      VARCHAR (10),
    @Body         NVARCHAR (1000) = NULL,
    @ActorUserId  BIGINT
AS
/*  Purpose : Sets the business's own SMS wording for one kind and culture; an empty body (or the default text)
              goes back to the platform default. Audited.
    Tenancy : Tenant-scoped.
    Errors  : 50400 Sms.TemplateInvalid.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET @Body = NULLIF(LTRIM(RTRIM(@Body)), N'');
    DECLARE @Default NVARCHAR (1000) = (SELECT Body FROM dbo.KB_NotificationTemplates WHERE TenantId IS NULL AND Kind = @Kind AND Channel = 'Sms' AND Culture = @Culture);
    IF @Default IS NULL
        THROW 50400, N'Sms.TemplateInvalid', 1;
    IF @Body = @Default
        SET @Body = NULL;

    BEGIN TRAN;
    IF @Body IS NULL
        DELETE dbo.KB_NotificationTemplates WHERE TenantId = @TenantId AND Kind = @Kind AND Channel = 'Sms' AND Culture = @Culture;
    ELSE
    BEGIN
        UPDATE dbo.KB_NotificationTemplates SET Body = @Body, ModifiedUtc = SYSUTCDATETIME(), ModifiedByUserId = @ActorUserId
         WHERE TenantId = @TenantId AND Kind = @Kind AND Channel = 'Sms' AND Culture = @Culture;
        IF @@ROWCOUNT = 0
            INSERT dbo.KB_NotificationTemplates (TenantId, Kind, Channel, Culture, Body, ModifiedByUserId)
            VALUES (@TenantId, @Kind, 'Sms', @Culture, @Body, @ActorUserId);
    END
    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, 'User', 'Sms.TemplateChanged', 'NotificationTemplate', @Kind + ':' + @Culture);
    COMMIT;
END
