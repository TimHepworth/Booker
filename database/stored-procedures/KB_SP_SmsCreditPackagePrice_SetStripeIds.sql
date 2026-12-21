CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsCreditPackagePrice_SetStripeIds
    @Code             VARCHAR (30),
    @CurrencyCode     CHAR (3),
    @StripePriceId    VARCHAR (100),
    @StripeProductId  VARCHAR (100) = NULL
AS
/*  Purpose : Links a package's active price to its Stripe one-time price (from configuration, per environment).
    Tenancy : Platform configuration.
    Errors  : 50404 no active price for that package and currency.
*/
BEGIN
    SET NOCOUNT ON;
    UPDATE x SET StripePriceId = @StripePriceId, StripeProductId = ISNULL(@StripeProductId, x.StripeProductId)
      FROM dbo.KB_SmsCreditPackagePrices AS x
      JOIN dbo.KB_SmsCreditPackages AS p ON p.SmsCreditPackageId = x.SmsCreditPackageId
     WHERE p.Code = @Code AND x.CurrencyCode = @CurrencyCode AND x.IsActive = 1;
    IF @@ROWCOUNT = 0
        THROW 50404, N'SMS package price not found.', 1;
END
