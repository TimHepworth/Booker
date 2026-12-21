CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsCreditPurchase_Abandon
    @TenantId             INT,
    @SmsCreditPurchaseId  BIGINT
AS
/*  Purpose : An automatic top-up whose payment could not even be attempted (Stripe unreachable): it is closed
              without credits so that the next run can try again. Only a pending purchase with no payment intent.
    Tenancy : Tenant-scoped.
*/
BEGIN
    SET NOCOUNT ON;
    UPDATE dbo.KB_SmsCreditPurchases SET StatusCode = 'Expired'
     WHERE TenantId = @TenantId AND SmsCreditPurchaseId = @SmsCreditPurchaseId AND StatusCode = 'Pending'
       AND StripePaymentIntentId IS NULL AND StripeCheckoutSessionId IS NULL;
END
