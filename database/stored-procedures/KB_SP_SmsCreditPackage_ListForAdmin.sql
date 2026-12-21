CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsCreditPackage_ListForAdmin
AS
/*  Purpose : SMS credit packages and every price they have had (spec §25), for the administrators.
    Tenancy : Platform (administrators only).
    Result  : 1 packages with the number sold; 2 prices (active first).
*/
BEGIN
    SET NOCOUNT ON;
    SELECT p.SmsCreditPackageId, p.Code, p.Credits, p.SortOrder, p.IsVisible, p.IsAvailable, p.IsRecommended,
           (SELECT COUNT(*) FROM dbo.KB_SmsCreditPurchases AS x WHERE x.SmsCreditPackageId = p.SmsCreditPackageId AND x.StatusCode <> 'Expired'
              AND x.StatusCode <> 'Pending') AS Sold
      FROM dbo.KB_SmsCreditPackages AS p
     ORDER BY p.SortOrder, p.Credits;

    SELECT x.SmsCreditPackagePriceId, x.SmsCreditPackageId, x.CurrencyCode, x.Amount, x.StripeProductId, x.StripePriceId, x.IsActive, x.CreatedUtc
      FROM dbo.KB_SmsCreditPackagePrices AS x
     ORDER BY x.SmsCreditPackageId, x.CurrencyCode, x.IsActive DESC, x.CreatedUtc DESC;
END
