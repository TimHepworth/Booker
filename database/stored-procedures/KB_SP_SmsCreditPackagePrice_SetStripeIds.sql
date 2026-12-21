CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsCreditPackagePrice_SetStripeIds
    @Code             VARCHAR (30),
    @CurrencyCode     CHAR (3),
    @StripePriceId    VARCHAR (100),
    @StripeProductId  VARCHAR (100) = NULL
AS
/*  Purpose : Links a package's active price to its Stripe one-time price (from configuration, per environment).
    Tenancy : Platform configuration.
              Configuration only fills a price that has no Stripe price yet: a price a platform administrator added
              (with its own Stripe price) is never replaced by configuration (ADR-095).
    Errors  : 50404 no active price for that package and currency.
    Result  : Applied (0 when the active price already had another Stripe price).
*/
BEGIN
    SET NOCOUNT ON;
    DECLARE @Current VARCHAR (100), @Found BIT = 0;
    SELECT @Current = x.StripePriceId, @Found = 1
      FROM dbo.KB_SmsCreditPackagePrices AS x
      JOIN dbo.KB_SmsCreditPackages AS p ON p.SmsCreditPackageId = x.SmsCreditPackageId
     WHERE p.Code = @Code AND x.CurrencyCode = @CurrencyCode AND x.IsActive = 1;
    IF @Found = 0
        THROW 50404, N'SMS package price not found.', 1;
    IF @Current IS NOT NULL AND @Current <> @StripePriceId
    BEGIN
        SELECT CAST(0 AS BIT) AS Applied;
        RETURN;
    END

    UPDATE x SET StripePriceId = @StripePriceId, StripeProductId = ISNULL(@StripeProductId, x.StripeProductId)
      FROM dbo.KB_SmsCreditPackagePrices AS x
      JOIN dbo.KB_SmsCreditPackages AS p ON p.SmsCreditPackageId = x.SmsCreditPackageId
     WHERE p.Code = @Code AND x.CurrencyCode = @CurrencyCode AND x.IsActive = 1;
    SELECT CAST(1 AS BIT) AS Applied;
END
