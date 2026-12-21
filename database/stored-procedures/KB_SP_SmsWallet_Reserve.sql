CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsWallet_Reserve
    @TenantId    INT,
    @Reference   VARCHAR (100),
    @Credits     INT,
    @ExpiresUtc  DATETIME2 (0)
AS
/*  Purpose : Holds credits for one message before it is sent (SMS.md §4.3). Moves them from available to reserved.
              Reserving the same reference again returns the first reservation; a different amount is a conflict.
    Tenancy : Tenant-scoped.
    Errors  : 50400 Sms.ReserveInvalid; 53001 not enough credits; 53002 same reference, different amount;
              50404 no wallet.
    Result  : SmsCreditReservationId, AvailableCredits, ReservedCredits, IsNew.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @Credits IS NULL OR @Credits <= 0 OR @Reference IS NULL OR LEN(@Reference) = 0 OR @ExpiresUtc IS NULL
        THROW 50400, N'Sms.ReserveInvalid', 1;

    DECLARE @Key VARCHAR (150) = 'reserve:' + @Reference;
    BEGIN TRAN;
    DECLARE @Available INT, @Reserved INT;
    SELECT @Available = AvailableCredits, @Reserved = ReservedCredits
      FROM dbo.KB_SmsWallets WITH (UPDLOCK, ROWLOCK, HOLDLOCK) WHERE TenantId = @TenantId;
    IF @Available IS NULL
        THROW 50404, N'SMS wallet not found.', 1;

    DECLARE @ExistingId BIGINT, @ExistingCredits INT;
    SELECT @ExistingId = SmsCreditReservationId, @ExistingCredits = CreditsReserved
      FROM dbo.KB_SmsCreditReservations WHERE TenantId = @TenantId AND Reference = @Reference;
    IF @ExistingId IS NOT NULL
    BEGIN
        COMMIT;
        IF @ExistingCredits <> @Credits
            THROW 53002, N'Sms.IdempotencyConflict', 1;
        SELECT @ExistingId AS SmsCreditReservationId, @Available AS AvailableCredits, @Reserved AS ReservedCredits, CAST(0 AS BIT) AS IsNew;
        RETURN;
    END

    IF @Available < @Credits
        THROW 53001, N'Sms.InsufficientCredits', 1;

    SET @Available -= @Credits;
    SET @Reserved += @Credits;
    UPDATE dbo.KB_SmsWallets SET AvailableCredits = @Available, ReservedCredits = @Reserved, ModifiedUtc = SYSUTCDATETIME() WHERE TenantId = @TenantId;
    INSERT dbo.KB_SmsCreditReservations (TenantId, Reference, CreditsReserved, ExpiresUtc) VALUES (@TenantId, @Reference, @Credits, @ExpiresUtc);
    DECLARE @ReservationId BIGINT = SCOPE_IDENTITY();
    INSERT dbo.KB_SmsCreditTransactions (TenantId, Kind, AvailableDelta, ReservedDelta, AvailableAfter, ReservedAfter, IdempotencyKey, Reference)
    VALUES (@TenantId, 'Reserve', -@Credits, @Credits, @Available, @Reserved, @Key, @Reference);
    COMMIT;

    SELECT @ReservationId AS SmsCreditReservationId, @Available AS AvailableCredits, @Reserved AS ReservedCredits, CAST(1 AS BIT) AS IsNew;
END
