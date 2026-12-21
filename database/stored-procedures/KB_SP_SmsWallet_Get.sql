CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsWallet_Get
    @TenantId  INT
AS
/*  Purpose : The business's SMS credit balance.
    Tenancy : Tenant-scoped.
    Result  : AvailableCredits, ReservedCredits, LifetimePurchased, LifetimeConsumed (zeros when there is no wallet).
*/
BEGIN
    SET NOCOUNT ON;
    SELECT ISNULL(MAX(AvailableCredits), 0) AS AvailableCredits, ISNULL(MAX(ReservedCredits), 0) AS ReservedCredits,
           ISNULL(MAX(LifetimePurchased), 0) AS LifetimePurchased, ISNULL(MAX(LifetimeConsumed), 0) AS LifetimeConsumed
      FROM dbo.KB_SmsWallets WHERE TenantId = @TenantId;
END
