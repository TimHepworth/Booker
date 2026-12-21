CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsCreditPackage_ListAvailable
    @CurrencyCode  CHAR (3)
AS
/*  Purpose : The credit packages a business can buy in its currency, smallest first, with their prices.
    Tenancy : Platform reference data.
    Result  : Code, Credits, Amount, CurrencyCode, IsRecommended, SortOrder, CanBuy (a Stripe price is linked).
*/
BEGIN
    SET NOCOUNT ON;
    SELECT p.Code, p.Credits, x.Amount, x.CurrencyCode, p.IsRecommended, p.SortOrder,
           CAST(CASE WHEN x.StripePriceId IS NULL THEN 0 ELSE 1 END AS BIT) AS CanBuy
      FROM dbo.KB_SmsCreditPackages AS p
      JOIN dbo.KB_SmsCreditPackagePrices AS x ON x.SmsCreditPackageId = p.SmsCreditPackageId AND x.IsActive = 1 AND x.CurrencyCode = @CurrencyCode
     WHERE p.IsVisible = 1 AND p.IsAvailable = 1
     ORDER BY p.SortOrder, p.Credits;
END
