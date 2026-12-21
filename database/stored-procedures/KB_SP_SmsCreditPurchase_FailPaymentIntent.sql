CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsCreditPurchase_FailPaymentIntent
    @StripePaymentIntentId  VARCHAR (100),
    @Reason                 VARCHAR (50)
AS
/*  Purpose : An automatic top-up's payment failed (for example the bank wants the owner to authenticate): the
              purchase closes without credits, automatic top-up pauses, and the owners are emailed (spec §29,
              SMS.md §7). Repeated events change nothing.
    Tenancy : Resolved from the payment intent Booker created.
    Result  : TenantId, Changed (no row: not an SMS top-up).
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @TenantId INT, @PurchaseId BIGINT;
    SELECT @TenantId = TenantId, @PurchaseId = SmsCreditPurchaseId FROM dbo.KB_SmsCreditPurchases WHERE StripePaymentIntentId = @StripePaymentIntentId AND IsAutomatic = 1;
    IF @TenantId IS NULL
        RETURN;

    BEGIN TRAN;
    UPDATE dbo.KB_SmsCreditPurchases SET StatusCode = 'Expired'
     WHERE TenantId = @TenantId AND SmsCreditPurchaseId = @PurchaseId AND StatusCode = 'Pending';
    DECLARE @Changed BIT = CAST(@@ROWCOUNT AS BIT);
    IF @Changed = 1
    BEGIN
        UPDATE dbo.KB_SmsSettings SET AutoTopUpPausedReason = LEFT(ISNULL(@Reason, 'PaymentFailed'), 50), ModifiedUtc = SYSUTCDATETIME()
         WHERE TenantId = @TenantId AND AutoTopUpEnabled = 1;
        INSERT dbo.KB_NotificationQueue (TenantId, Kind, Channel, ScheduledForUtc, IdempotencyKey)
        VALUES (@TenantId, 'AutoTopUpFailed', 'Email', SYSUTCDATETIME(), CONCAT('email:autotopupfail:', @TenantId, ':', @PurchaseId));
        INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
        VALUES (@TenantId, NULL, 'Webhook', 'Sms.AutoTopUpFailed', 'SmsCreditPurchase', CAST(@PurchaseId AS VARCHAR (64)));
    END
    COMMIT;
    SELECT @TenantId AS TenantId, @Changed AS Changed;
END
