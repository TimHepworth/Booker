CREATE OR ALTER PROCEDURE dbo.KB_SP_StripeWebhookEvent_Requeue
    @StripeWebhookEventId  BIGINT,
    @ActorUserId           BIGINT
AS
/*  Purpose : A platform administrator asks for a failed or dead webhook event to be processed again (after fixing
              the cause). The worker picks it up on its next run; processing is idempotent. Audited.
    Tenancy : Platform (administrators only).
    Errors  : 50404 not found; 50410 the event is not failed or dead.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRAN;
    DECLARE @Status VARCHAR (12), @EventId VARCHAR (100);
    SELECT @Status = ProcessingStatus, @EventId = StripeEventId
      FROM dbo.KB_StripeWebhookEvents WITH (UPDLOCK, HOLDLOCK)
     WHERE StripeWebhookEventId = @StripeWebhookEventId;
    IF @Status IS NULL
        THROW 50404, N'Webhook event not found.', 1;
    IF @Status NOT IN ('Failed', 'Dead')
        THROW 50410, N'WebhookNotFailed', 1;

    UPDATE dbo.KB_StripeWebhookEvents
       SET ProcessingStatus = 'Pending', Attempts = 0, NextAttemptUtc = SYSUTCDATETIME(), LockedUntilUtc = NULL
     WHERE StripeWebhookEventId = @StripeWebhookEventId;

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId, DetailsJson)
    VALUES (NULL, @ActorUserId, 'PlatformAdmin', 'Webhook.Requeued', 'StripeWebhookEvent', @EventId,
            (SELECT @Status AS previousStatus FOR JSON PATH, WITHOUT_ARRAY_WRAPPER));
    COMMIT;
END
