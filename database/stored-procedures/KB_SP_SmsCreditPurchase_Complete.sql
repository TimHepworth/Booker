CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsCreditPurchase_Complete
    @StripeCheckoutSessionId  VARCHAR (200),
    @StripePaymentIntentId    VARCHAR (100),
    @AmountPaid               DECIMAL (10, 2),
    @CurrencyCode             CHAR (3)
AS
/*  Purpose : Adds the credits of a purchase once Stripe confirms the payment (the session just fetched from Stripe,
              never the browser's return). Exactly once per session: a repeated event changes nothing. A payment
              that does not match the purchase's price and currency adds nothing.
    Tenancy : Resolved from the Checkout session Booker created.
    Errors  : 50404 not a Booker SMS purchase; 50400 Sms.AmountMismatch.
    Result  : TenantId, SmsCreditPurchaseId, Credits, IsNew.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @TenantId INT = (SELECT TenantId FROM dbo.KB_SmsCreditPurchases WHERE StripeCheckoutSessionId = @StripeCheckoutSessionId);
    IF @TenantId IS NULL
        THROW 50404, N'SMS purchase not found.', 1;

    BEGIN TRAN;
    DECLARE @Available INT, @Reserved INT;
    SELECT @Available = AvailableCredits, @Reserved = ReservedCredits
      FROM dbo.KB_SmsWallets WITH (UPDLOCK, ROWLOCK, HOLDLOCK) WHERE TenantId = @TenantId;
    IF @Available IS NULL
        THROW 50404, N'SMS wallet not found.', 1;

    DECLARE @PurchaseId BIGINT, @Credits INT, @Amount DECIMAL (10, 2), @Currency CHAR (3), @Status VARCHAR (20), @IsAutomatic BIT;
    SELECT @PurchaseId = SmsCreditPurchaseId, @Credits = Credits, @Amount = Amount, @Currency = CurrencyCode, @Status = StatusCode,
           @IsAutomatic = IsAutomatic
      FROM dbo.KB_SmsCreditPurchases WITH (UPDLOCK, HOLDLOCK)
     WHERE TenantId = @TenantId AND StripeCheckoutSessionId = @StripeCheckoutSessionId;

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
    UPDATE dbo.KB_SmsCreditPurchases SET StatusCode = 'Paid', StripePaymentIntentId = @StripePaymentIntentId, CreditedUtc = SYSUTCDATETIME()
     WHERE TenantId = @TenantId AND SmsCreditPurchaseId = @PurchaseId;
    INSERT dbo.KB_SmsCreditTransactions (TenantId, Kind, AvailableDelta, ReservedDelta, AvailableAfter, ReservedAfter, IdempotencyKey, Reference)
    VALUES (@TenantId, CASE WHEN @IsAutomatic = 1 THEN 'AutoTopUp' ELSE 'Purchase' END, @Credits, 0, @Available, @Reserved,
            'purchase:' + @StripeCheckoutSessionId, CAST(@PurchaseId AS VARCHAR (100)));
    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, NULL, 'Webhook', 'Sms.CreditsPurchased', 'SmsCreditPurchase', CAST(@PurchaseId AS VARCHAR (64)));
    COMMIT;

    SELECT @TenantId AS TenantId, @PurchaseId AS SmsCreditPurchaseId, @Credits AS Credits, CAST(1 AS BIT) AS IsNew;
END
