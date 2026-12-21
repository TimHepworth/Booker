CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsCreditPurchase_Create
    @TenantId      INT,
    @PackageCode   VARCHAR (30),
    @CurrencyCode  CHAR (3),
    @ActorUserId   BIGINT = NULL,
    @IsAutomatic   BIT = 0
AS
/*  Purpose : Starts a credit purchase at today's price for the package. No credits are added here: only the
              verified payment (KB_SP_SmsCreditPurchase_Complete) adds them.
    Tenancy : Tenant-scoped.
    Errors  : 50400 Sms.PackageUnavailable.
    Result  : SmsCreditPurchaseId, Credits, Amount, CurrencyCode, StripePriceId.
*/
BEGIN
    SET NOCOUNT ON;
    DECLARE @PackageId SMALLINT, @PriceId INT, @Credits INT, @Amount DECIMAL (10, 2), @StripePriceId VARCHAR (100);
    SELECT @PackageId = p.SmsCreditPackageId, @PriceId = x.SmsCreditPackagePriceId, @Credits = p.Credits, @Amount = x.Amount,
           @StripePriceId = x.StripePriceId
      FROM dbo.KB_SmsCreditPackages AS p
      JOIN dbo.KB_SmsCreditPackagePrices AS x ON x.SmsCreditPackageId = p.SmsCreditPackageId AND x.IsActive = 1 AND x.CurrencyCode = @CurrencyCode
     WHERE p.Code = @PackageCode AND p.IsVisible = 1 AND p.IsAvailable = 1;
    IF @StripePriceId IS NULL OR NOT EXISTS (SELECT 1 FROM dbo.KB_SmsWallets WHERE TenantId = @TenantId)
        THROW 50400, N'Sms.PackageUnavailable', 1;

    INSERT dbo.KB_SmsCreditPurchases (TenantId, SmsCreditPackageId, SmsCreditPackagePriceId, Credits, Amount, CurrencyCode, StripePriceId, IsAutomatic, RequestedByUserId)
    VALUES (@TenantId, @PackageId, @PriceId, @Credits, @Amount, @CurrencyCode, @StripePriceId, ISNULL(@IsAutomatic, 0), @ActorUserId);

    SELECT CAST(SCOPE_IDENTITY() AS BIGINT) AS SmsCreditPurchaseId, @Credits AS Credits, @Amount AS Amount, @CurrencyCode AS CurrencyCode,
           @StripePriceId AS StripePriceId;
END
