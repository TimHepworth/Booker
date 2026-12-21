CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsWallet_SettleUsage
    @TenantId       INT,
    @Reference      VARCHAR (100),
    @BilledCredits  INT
AS
/*  Purpose : The provider reports the segments it actually billed for a sent message (SMS.md §4.3). Fewer than
              consumed: the difference goes back to available. More: the extra is taken from available, as far as
              it goes; any remainder is absorbed by the platform and recorded, and the balance never goes negative.
              Settling again with the same count changes nothing.
    Tenancy : Tenant-scoped.
    Errors  : 50404 no reservation; 50400 Sms.ReservationNotConsumed, Sms.UsageInvalid; 53002 settled with another count.
    Result  : CreditsConsumed, CreditsAbsorbed, AvailableCredits, ReservedCredits, IsNew.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @BilledCredits IS NULL OR @BilledCredits < 0
        THROW 50400, N'Sms.UsageInvalid', 1;

    BEGIN TRAN;
    DECLARE @Available INT, @Reserved INT;
    SELECT @Available = AvailableCredits, @Reserved = ReservedCredits
      FROM dbo.KB_SmsWallets WITH (UPDLOCK, ROWLOCK, HOLDLOCK) WHERE TenantId = @TenantId;
    IF @Available IS NULL
        THROW 50404, N'SMS wallet not found.', 1;

    DECLARE @Status VARCHAR (20), @Consumed INT, @Billed INT, @Found BIT = 0;
    SELECT @Found = 1, @Status = StatusCode, @Consumed = CreditsConsumed, @Billed = BilledCredits
      FROM dbo.KB_SmsCreditReservations WHERE TenantId = @TenantId AND Reference = @Reference;
    IF @Found = 0
        THROW 50404, N'SMS reservation not found.', 1;
    IF @Status <> 'Consumed'
        THROW 50400, N'Sms.ReservationNotConsumed', 1;
    IF @Billed IS NOT NULL
    BEGIN
        COMMIT;
        IF @Billed <> @BilledCredits
            THROW 53002, N'Sms.IdempotencyConflict', 1;
        SELECT @Consumed AS CreditsConsumed, @Billed - @Consumed AS CreditsAbsorbed, @Available AS AvailableCredits, @Reserved AS ReservedCredits,
               CAST(0 AS BIT) AS IsNew;
        RETURN;
    END

    DECLARE @Difference INT = @BilledCredits - @Consumed, @Take INT = 0, @Absorbed INT = 0;
    IF @Difference < 0
    BEGIN
        SET @Available -= @Difference;
        UPDATE dbo.KB_SmsWallets SET AvailableCredits = @Available, LifetimeConsumed += @Difference, ModifiedUtc = SYSUTCDATETIME() WHERE TenantId = @TenantId;
        INSERT dbo.KB_SmsCreditTransactions (TenantId, Kind, AvailableDelta, ReservedDelta, AvailableAfter, ReservedAfter, IdempotencyKey, Reference, Note)
        VALUES (@TenantId, 'UsageCorrection', -@Difference, 0, @Available, @Reserved, 'usage:' + @Reference, @Reference, N'Billed fewer segments than estimated');
        SET @Consumed = @BilledCredits;
    END
    ELSE IF @Difference > 0
    BEGIN
        SET @Take = CASE WHEN @Available < @Difference THEN @Available ELSE @Difference END;
        SET @Absorbed = @Difference - @Take;
        IF @Take > 0
        BEGIN
            SET @Available -= @Take;
            UPDATE dbo.KB_SmsWallets SET AvailableCredits = @Available, LifetimeConsumed += @Take, ModifiedUtc = SYSUTCDATETIME() WHERE TenantId = @TenantId;
            INSERT dbo.KB_SmsCreditTransactions (TenantId, Kind, AvailableDelta, ReservedDelta, AvailableAfter, ReservedAfter, IdempotencyKey, Reference, Note)
            VALUES (@TenantId, 'UsageCorrection', -@Take, 0, @Available, @Reserved, 'usage:' + @Reference, @Reference, N'Billed more segments than estimated');
        END
        IF @Absorbed > 0
            INSERT dbo.KB_SmsCreditTransactions (TenantId, Kind, AvailableDelta, ReservedDelta, AvailableAfter, ReservedAfter, IdempotencyKey, Reference, Note)
            VALUES (@TenantId, 'ProviderVarianceAbsorbed', 0, 0, @Available, @Reserved, 'usage-absorbed:' + @Reference, @Reference,
                    CONCAT(N'Absorbed by the platform: ', @Absorbed, N' credit(s)'));
        SET @Consumed += @Take;
    END

    UPDATE dbo.KB_SmsCreditReservations SET CreditsConsumed = @Consumed, BilledCredits = @BilledCredits
     WHERE TenantId = @TenantId AND Reference = @Reference;
    COMMIT;

    SELECT @Consumed AS CreditsConsumed, @Absorbed AS CreditsAbsorbed, @Available AS AvailableCredits, @Reserved AS ReservedCredits, CAST(1 AS BIT) AS IsNew;
END
