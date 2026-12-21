CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsWallet_ReleaseExpired
    @BatchSize  INT = 100
AS
/*  Purpose : Gives back the credits of reservations whose message was never sent before the hold ended. Each one
              is released in its own transaction under its wallet's lock, exactly as KB_SP_SmsWallet_Release does.
    Tenancy : All businesses (background job); each release is tenant-scoped.
    Result  : Released (count).
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Due TABLE (Id INT IDENTITY (1, 1) PRIMARY KEY, TenantId INT, Reference VARCHAR (100));
    INSERT @Due (TenantId, Reference)
    SELECT TOP (CASE WHEN @BatchSize BETWEEN 1 AND 1000 THEN @BatchSize ELSE 100 END) TenantId, Reference
      FROM dbo.KB_SmsCreditReservations
     WHERE StatusCode = 'Active' AND ExpiresUtc <= SYSUTCDATETIME()
     ORDER BY ExpiresUtc;

    DECLARE @Index INT = 1, @Count INT = (SELECT COUNT(*) FROM @Due), @Released INT = 0;
    DECLARE @TenantId INT, @Reference VARCHAR (100), @Available INT, @Reserved INT, @Credits INT;
    WHILE @Index <= @Count
    BEGIN
        SELECT @TenantId = TenantId, @Reference = Reference FROM @Due WHERE Id = @Index;
        BEGIN TRAN;
        SELECT @Available = AvailableCredits, @Reserved = ReservedCredits
          FROM dbo.KB_SmsWallets WITH (UPDLOCK, ROWLOCK, HOLDLOCK) WHERE TenantId = @TenantId;
        SET @Credits = NULL;
        SELECT @Credits = CreditsReserved FROM dbo.KB_SmsCreditReservations
         WHERE TenantId = @TenantId AND Reference = @Reference AND StatusCode = 'Active' AND ExpiresUtc <= SYSUTCDATETIME();
        IF @Credits IS NOT NULL
        BEGIN
            SET @Available += @Credits;
            SET @Reserved -= @Credits;
            UPDATE dbo.KB_SmsWallets SET AvailableCredits = @Available, ReservedCredits = @Reserved, ModifiedUtc = SYSUTCDATETIME() WHERE TenantId = @TenantId;
            UPDATE dbo.KB_SmsCreditReservations SET StatusCode = 'Released', SettledUtc = SYSUTCDATETIME()
             WHERE TenantId = @TenantId AND Reference = @Reference;
            INSERT dbo.KB_SmsCreditTransactions (TenantId, Kind, AvailableDelta, ReservedDelta, AvailableAfter, ReservedAfter, IdempotencyKey, Reference, Note)
            VALUES (@TenantId, 'Release', @Credits, -@Credits, @Available, @Reserved, 'release:' + @Reference, @Reference, N'Expired');
            SET @Released += 1;
        END
        COMMIT;
        SET @Index += 1;
    END

    SELECT @Released AS Released;
END
