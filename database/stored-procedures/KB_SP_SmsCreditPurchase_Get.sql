CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsCreditPurchase_Get
    @TenantId             INT,
    @SmsCreditPurchaseId  BIGINT
AS
/*  Purpose : One credit purchase of the business.
    Tenancy : Tenant-scoped.
    Result  : SmsCreditPurchaseId, Credits, Amount, CurrencyCode, StatusCode, IsAutomatic, StripeCheckoutSessionId, RefundedAmount, CreditsRemoved, RefundShortfall, CreatedUtc, CreditedUtc (no row when not found).
*/
BEGIN
    SET NOCOUNT ON;
    SELECT SmsCreditPurchaseId, Credits, Amount, CurrencyCode, StatusCode, IsAutomatic, StripeCheckoutSessionId, RefundedAmount,
           CreditsRemoved, RefundShortfall, CreatedUtc, CreditedUtc
      FROM dbo.KB_SmsCreditPurchases WHERE TenantId = @TenantId AND SmsCreditPurchaseId = @SmsCreditPurchaseId;
END
