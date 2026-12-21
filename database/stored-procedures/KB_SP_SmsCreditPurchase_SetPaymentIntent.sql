CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsCreditPurchase_SetPaymentIntent
    @TenantId               INT,
    @SmsCreditPurchaseId    BIGINT,
    @StripePaymentIntentId  VARCHAR (100)
AS
/*  Purpose : Links an automatic top-up to the off-session payment intent created for it. No credits yet.
    Tenancy : Tenant-scoped.
*/
BEGIN
    SET NOCOUNT ON;
    UPDATE dbo.KB_SmsCreditPurchases SET StripePaymentIntentId = @StripePaymentIntentId
     WHERE TenantId = @TenantId AND SmsCreditPurchaseId = @SmsCreditPurchaseId AND StripePaymentIntentId IS NULL;
END
