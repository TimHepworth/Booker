CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsWallet_Release
    @TenantId   INT,
    @Reference  VARCHAR (100),
    @Note       NVARCHAR (400) = NULL
AS
/*  Purpose : The message was not sent (refused before the provider charged, or the hold expired): the reserved
              credits go back to available. Releasing twice changes nothing.
    Tenancy : Tenant-scoped.
    Errors  : 50404 no reservation; 50400 Sms.ReservationConsumed.
    Result  : CreditsReleased, AvailableCredits, ReservedCredits, IsNew.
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

    DECLARE @Credits INT, @Status VARCHAR (20);
    SELECT @Credits = CreditsReserved, @Status = StatusCode
      FROM dbo.KB_SmsCreditReservations WHERE TenantId = @TenantId AND Reference = @Reference;
    IF @Credits IS NULL
        THROW 50404, N'SMS reservation not found.', 1;
    IF @Status = 'Consumed'
        THROW 50400, N'Sms.ReservationConsumed', 1;
    IF @Status = 'Released'
    BEGIN
        COMMIT;
        SELECT @Credits AS CreditsReleased, @Available AS AvailableCredits, @Reserved AS ReservedCredits, CAST(0 AS BIT) AS IsNew;
        RETURN;
    END

    SET @Available += @Credits;
    SET @Reserved -= @Credits;
    UPDATE dbo.KB_SmsWallets SET AvailableCredits = @Available, ReservedCredits = @Reserved, ModifiedUtc = SYSUTCDATETIME() WHERE TenantId = @TenantId;
    UPDATE dbo.KB_SmsCreditReservations SET StatusCode = 'Released', SettledUtc = SYSUTCDATETIME()
     WHERE TenantId = @TenantId AND Reference = @Reference;
    INSERT dbo.KB_SmsCreditTransactions (TenantId, Kind, AvailableDelta, ReservedDelta, AvailableAfter, ReservedAfter, IdempotencyKey, Reference, Note)
    VALUES (@TenantId, 'Release', @Credits, -@Credits, @Available, @Reserved, 'release:' + @Reference, @Reference, @Note);
    COMMIT;

    SELECT @Credits AS CreditsReleased, @Available AS AvailableCredits, @Reserved AS ReservedCredits, CAST(1 AS BIT) AS IsNew;
END
