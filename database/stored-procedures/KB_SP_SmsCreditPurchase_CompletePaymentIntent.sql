CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsCreditPurchase_CompletePaymentIntent
    @StripePaymentIntentId  VARCHAR (100),
    @AmountPaid             DECIMAL (10, 2),
    @CurrencyCode           CHAR (3)
AS
/*  Purpose : Adds the credits of an automatic top-up once Stripe confirms its payment intent succeeded (fetched
              from Stripe, never assumed). Exactly once; a payment that does not match adds nothing. The business is
              told by email when it asked to be.
    Tenancy : Resolved from the payment intent Booker created.
    Errors  : 50400 Sms.AmountMismatch.
    Result  : TenantId, SmsCreditPurchaseId, Credits, IsNew (no row: not an SMS top-up).
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @TenantId INT = (SELECT TenantId FROM dbo.KB_SmsCreditPurchases WHERE StripePaymentIntentId = @StripePaymentIntentId AND IsAutomatic = 1);
    IF @TenantId IS NULL
        RETURN;

    BEGIN TRAN;
    DECLARE @Available INT, @Reserved INT;
    SELECT @Available = AvailableCredits, @Reserved = ReservedCredits
      FROM dbo.KB_SmsWallets WITH (UPDLOCK, ROWLOCK, HOLDLOCK) WHERE TenantId = @TenantId;

    DECLARE @PurchaseId BIGINT, @Credits INT, @Amount DECIMAL (10, 2), @Currency CHAR (3), @Status VARCHAR (20), @IsAutomatic BIT;
    SELECT @PurchaseId = SmsCreditPurchaseId, @Credits = Credits, @Amount = Amount, @Currency = CurrencyCode, @Status = StatusCode, @IsAutomatic = IsAutomatic
      FROM dbo.KB_SmsCreditPurchases WITH (UPDLOCK, HOLDLOCK)
     WHERE TenantId = @TenantId AND StripePaymentIntentId = @StripePaymentIntentId;

    IF @Status NOT IN ('Pending', 'Expired')
    BEGIN
        COMMIT;
        SELECT @TenantId AS TenantId, @PurchaseId AS SmsCreditPurchaseId, @Credits AS Credits, CAST(0 AS BIT) AS IsNew;
        RETURN;
    END

    IF @AmountPaid IS NULL OR @AmountPaid <> @Amount OR @CurrencyCode IS NULL OR UPPER(@CurrencyCode) <> @Currency
        THROW 50400, N'Sms.AmountMismatch', 1;

    SET @Available += @Credits;
    UPDATE dbo.KB_SmsWallets SET AvailableCredits = @Available, LifetimePurchased += @Credits, ModifiedUtc = SYSUTCDATETIME() WHERE TenantId = @TenantId;
    UPDATE dbo.KB_SmsCreditPurchases SET StatusCode = 'Paid', CreditedUtc = SYSUTCDATETIME() WHERE TenantId = @TenantId AND SmsCreditPurchaseId = @PurchaseId;
    INSERT dbo.KB_SmsCreditTransactions (TenantId, Kind, AvailableDelta, ReservedDelta, AvailableAfter, ReservedAfter, IdempotencyKey, Reference)
    VALUES (@TenantId, CASE WHEN @IsAutomatic = 1 THEN 'AutoTopUp' ELSE 'Purchase' END, @Credits, 0, @Available, @Reserved,
            'purchase:' + @StripePaymentIntentId, CAST(@PurchaseId AS VARCHAR (100)));
    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, NULL, 'Webhook', 'Sms.CreditsPurchased', 'SmsCreditPurchase', CAST(@PurchaseId AS VARCHAR (64)));
    IF @IsAutomatic = 1 AND EXISTS (SELECT 1 FROM dbo.KB_SmsSettings WHERE TenantId = @TenantId AND AutoTopUpNotify = 1)
        INSERT dbo.KB_NotificationQueue (TenantId, Kind, Channel, ScheduledForUtc, IdempotencyKey, DataJson)
        VALUES (@TenantId, 'AutoTopUpSucceeded', 'Email', SYSUTCDATETIME(), CONCAT('email:autotopup:', @TenantId, ':', @PurchaseId),
                (SELECT @Credits AS credits, @Amount AS amount, @Currency AS currency FOR JSON PATH, WITHOUT_ARRAY_WRAPPER));
    COMMIT;

    SELECT @TenantId AS TenantId, @PurchaseId AS SmsCreditPurchaseId, @Credits AS Credits, CAST(1 AS BIT) AS IsNew;
END
