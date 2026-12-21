CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsWallet_Adjust
    @TenantId        INT,
    @Credits         INT,
    @Reason          NVARCHAR (400),
    @ActorUserId     BIGINT,
    @IdempotencyKey  VARCHAR (100)
AS
/*  Purpose : An administrative correction of a business's credits, up or down, with a reason, audited. It can
              never take the balance below zero. Repeating the same key returns the first result.
    Tenancy : Tenant-scoped.
    Errors  : 50400 Sms.AdjustInvalid, Sms.ReasonRequired, Sms.AdjustTooLarge; 53002 same key, different amount.
    Result  : SmsCreditTransactionId, AvailableCredits, ReservedCredits, IsNew.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @Credits IS NULL OR @Credits = 0 OR @IdempotencyKey IS NULL OR LEN(@IdempotencyKey) = 0
        THROW 50400, N'Sms.AdjustInvalid', 1;
    IF @Reason IS NULL OR LEN(LTRIM(@Reason)) = 0
        THROW 50400, N'Sms.ReasonRequired', 1;

    DECLARE @Key VARCHAR (150) = 'adjust:' + @IdempotencyKey;
    BEGIN TRAN;
    DECLARE @Available INT, @Reserved INT;
    SELECT @Available = AvailableCredits, @Reserved = ReservedCredits
      FROM dbo.KB_SmsWallets WITH (UPDLOCK, ROWLOCK, HOLDLOCK) WHERE TenantId = @TenantId;
    IF @Available IS NULL
        THROW 50404, N'SMS wallet not found.', 1;

    DECLARE @ExistingId BIGINT, @ExistingDelta INT;
    SELECT @ExistingId = SmsCreditTransactionId, @ExistingDelta = AvailableDelta
      FROM dbo.KB_SmsCreditTransactions WHERE TenantId = @TenantId AND IdempotencyKey = @Key;
    IF @ExistingId IS NOT NULL
    BEGIN
        COMMIT;
        IF @ExistingDelta <> @Credits
            THROW 53002, N'Sms.IdempotencyConflict', 1;
        SELECT @ExistingId AS SmsCreditTransactionId, @Available AS AvailableCredits, @Reserved AS ReservedCredits, CAST(0 AS BIT) AS IsNew;
        RETURN;
    END

    IF @Available + @Credits < 0
        THROW 50400, N'Sms.AdjustTooLarge', 1;

    SET @Available += @Credits;
    UPDATE dbo.KB_SmsWallets SET AvailableCredits = @Available, ModifiedUtc = SYSUTCDATETIME() WHERE TenantId = @TenantId;
    INSERT dbo.KB_SmsCreditTransactions (TenantId, Kind, AvailableDelta, ReservedDelta, AvailableAfter, ReservedAfter, IdempotencyKey, ActorUserId, Note)
    VALUES (@TenantId, 'AdminAdjustment', @Credits, 0, @Available, @Reserved, @Key, @ActorUserId, @Reason);
    DECLARE @TransactionId BIGINT = SCOPE_IDENTITY();
    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, CASE WHEN @ActorUserId IS NULL THEN 'System' ELSE 'User' END, 'Sms.CreditsAdjusted', 'SmsWallet',
            CAST(@TenantId AS VARCHAR (64)));
    COMMIT;

    SELECT @TransactionId AS SmsCreditTransactionId, @Available AS AvailableCredits, @Reserved AS ReservedCredits, CAST(1 AS BIT) AS IsNew;
END
