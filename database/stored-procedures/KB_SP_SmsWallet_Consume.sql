CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsWallet_Consume
    @TenantId   INT,
    @Reference  VARCHAR (100)
AS
/*  Purpose : The provider accepted the message: the reserved credits are spent. Consuming twice changes nothing.
    Tenancy : Tenant-scoped.
    Errors  : 50404 no reservation; 50400 Sms.ReservationReleased.
    Result  : CreditsConsumed, AvailableCredits, ReservedCredits, IsNew.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRAN;
    DECLARE @Available INT, @Reserved INT;
    SELECT @Available = AvailableCredits, @Reserved = ReservedCredits
      FROM dbo.KB_SmsWallets WITH (UPDLOCK, ROWLOCK, HOLDLOCK) WHERE TenantId = @TenantId;
    IF @Available IS NULL
        THROW 50404, N'SMS wallet not found.', 1;

    DECLARE @Credits INT, @Status VARCHAR (20), @Consumed INT;
    SELECT @Credits = CreditsReserved, @Status = StatusCode, @Consumed = CreditsConsumed
      FROM dbo.KB_SmsCreditReservations WHERE TenantId = @TenantId AND Reference = @Reference;
    IF @Credits IS NULL
        THROW 50404, N'SMS reservation not found.', 1;
    IF @Status = 'Released'
        THROW 50400, N'Sms.ReservationReleased', 1;
    IF @Status = 'Consumed'
    BEGIN
        COMMIT;
        SELECT @Consumed AS CreditsConsumed, @Available AS AvailableCredits, @Reserved AS ReservedCredits, CAST(0 AS BIT) AS IsNew;
        RETURN;
    END

    SET @Reserved -= @Credits;
    UPDATE dbo.KB_SmsWallets SET ReservedCredits = @Reserved, LifetimeConsumed += @Credits, ModifiedUtc = SYSUTCDATETIME() WHERE TenantId = @TenantId;
    UPDATE dbo.KB_SmsCreditReservations SET StatusCode = 'Consumed', CreditsConsumed = @Credits, SettledUtc = SYSUTCDATETIME()
     WHERE TenantId = @TenantId AND Reference = @Reference;
    INSERT dbo.KB_SmsCreditTransactions (TenantId, Kind, AvailableDelta, ReservedDelta, AvailableAfter, ReservedAfter, IdempotencyKey, Reference)
    VALUES (@TenantId, 'Consume', 0, -@Credits, @Available, @Reserved, 'consume:' + @Reference, @Reference);
    COMMIT;

    SELECT @Credits AS CreditsConsumed, @Available AS AvailableCredits, @Reserved AS ReservedCredits, CAST(1 AS BIT) AS IsNew;
END
