CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsCreditPurchase_ApplyRefund
    @StripePaymentIntentId  VARCHAR (100),
    @RefundedAmount         DECIMAL (10, 2)
AS
/*  Purpose : Stripe reports how much of a credit purchase has been refunded in total (SMS.md §3.3). The matching
              share of its credits is removed from the wallet, as far as the available balance goes; credits
              already used are recorded as a shortfall for review, and the balance never goes negative. A total
              already applied changes nothing.
    Tenancy : Resolved from the payment intent of a Booker SMS purchase.
    Result  : TenantId, SmsCreditPurchaseId, CreditsRemoved, Shortfall, IsNew (no row when not an SMS purchase).
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @TenantId INT = (SELECT TenantId FROM dbo.KB_SmsCreditPurchases WHERE StripePaymentIntentId = @StripePaymentIntentId);
    IF @TenantId IS NULL
        RETURN;

    BEGIN TRAN;
    DECLARE @Available INT, @Reserved INT;
    SELECT @Available = AvailableCredits, @Reserved = ReservedCredits
      FROM dbo.KB_SmsWallets WITH (UPDLOCK, ROWLOCK, HOLDLOCK) WHERE TenantId = @TenantId;
    IF @Available IS NULL
        THROW 50404, N'SMS wallet not found.', 1;

    DECLARE @PurchaseId BIGINT, @Credits INT, @Amount DECIMAL (10, 2), @Refunded DECIMAL (10, 2), @Removed INT, @Shortfall INT;
    SELECT @PurchaseId = SmsCreditPurchaseId, @Credits = Credits, @Amount = Amount, @Refunded = RefundedAmount, @Removed = CreditsRemoved,
           @Shortfall = RefundShortfall
      FROM dbo.KB_SmsCreditPurchases WITH (UPDLOCK, HOLDLOCK)
     WHERE TenantId = @TenantId AND StripePaymentIntentId = @StripePaymentIntentId;

    IF @RefundedAmount IS NULL OR @RefundedAmount <= @Refunded
    BEGIN
        COMMIT;
        SELECT @TenantId AS TenantId, @PurchaseId AS SmsCreditPurchaseId, 0 AS CreditsRemoved, 0 AS Shortfall, CAST(0 AS BIT) AS IsNew;
        RETURN;
    END

    IF @RefundedAmount > @Amount SET @RefundedAmount = @Amount;
    DECLARE @Target INT = CASE WHEN @RefundedAmount >= @Amount THEN @Credits ELSE CAST(CEILING(@Credits * @RefundedAmount / @Amount) AS INT) END;
    DECLARE @ToRemove INT = @Target - @Removed - @Shortfall;
    IF @ToRemove < 0 SET @ToRemove = 0;
    DECLARE @Take INT = CASE WHEN @Available < @ToRemove THEN @Available ELSE @ToRemove END;
    DECLARE @Short INT = @ToRemove - @Take;

    SET @Available -= @Take;
    UPDATE dbo.KB_SmsWallets SET AvailableCredits = @Available, ModifiedUtc = SYSUTCDATETIME() WHERE TenantId = @TenantId;
    UPDATE dbo.KB_SmsCreditPurchases
       SET RefundedAmount = @RefundedAmount, CreditsRemoved = @Removed + @Take, RefundShortfall = @Shortfall + @Short,
           StatusCode = CASE WHEN @RefundedAmount >= @Amount THEN 'Refunded' ELSE 'PartiallyRefunded' END
     WHERE TenantId = @TenantId AND SmsCreditPurchaseId = @PurchaseId;
    INSERT dbo.KB_SmsCreditTransactions (TenantId, Kind, AvailableDelta, ReservedDelta, AvailableAfter, ReservedAfter, IdempotencyKey, Reference, Note)
    VALUES (@TenantId, 'RefundAdjustment', -@Take, 0, @Available, @Reserved,
            CONCAT('refund:', @StripePaymentIntentId, ':', CONVERT(VARCHAR (20), @RefundedAmount)), CAST(@PurchaseId AS VARCHAR (100)),
            CASE WHEN @Short > 0 THEN CONCAT(N'Credits already used, not removed: ', @Short) END);
    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, NULL, 'Webhook', 'Sms.PurchaseRefunded', 'SmsCreditPurchase', CAST(@PurchaseId AS VARCHAR (64)));
    COMMIT;

    SELECT @TenantId AS TenantId, @PurchaseId AS SmsCreditPurchaseId, @Take AS CreditsRemoved, @Short AS Shortfall, CAST(1 AS BIT) AS IsNew;
END
