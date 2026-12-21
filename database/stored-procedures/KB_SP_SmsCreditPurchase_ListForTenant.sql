CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsCreditPurchase_ListForTenant
    @TenantId  INT,
    @Top       INT = 50
AS
/*  Purpose : The business's credit purchases, newest first (purchases that were never paid are left out).
    Tenancy : Tenant-scoped.
    Result  : SmsCreditPurchaseId, Credits, Amount, CurrencyCode, StatusCode, IsAutomatic, StripeCheckoutSessionId, RefundedAmount, CreditsRemoved, RefundShortfall, CreatedUtc, CreditedUtc.
*/
BEGIN
    SET NOCOUNT ON;
    SELECT TOP (CASE WHEN @Top BETWEEN 1 AND 200 THEN @Top ELSE 50 END) SmsCreditPurchaseId, Credits, Amount, CurrencyCode, StatusCode, IsAutomatic, StripeCheckoutSessionId, RefundedAmount,
           CreditsRemoved, RefundShortfall, CreatedUtc, CreditedUtc
      FROM dbo.KB_SmsCreditPurchases WHERE TenantId = @TenantId AND StatusCode NOT IN ('Pending', 'Expired')
     ORDER BY SmsCreditPurchaseId DESC;
END
