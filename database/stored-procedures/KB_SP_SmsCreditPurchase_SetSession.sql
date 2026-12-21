CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsCreditPurchase_SetSession
    @TenantId                 INT,
    @SmsCreditPurchaseId      BIGINT,
    @StripeCheckoutSessionId  VARCHAR (200)
AS
/*  Purpose : Records the Checkout session a purchase is paid through.
    Tenancy : Tenant-scoped.
    Errors  : 50404 purchase not found.
*/
BEGIN
    SET NOCOUNT ON;
    UPDATE dbo.KB_SmsCreditPurchases SET StripeCheckoutSessionId = @StripeCheckoutSessionId
     WHERE TenantId = @TenantId AND SmsCreditPurchaseId = @SmsCreditPurchaseId AND StatusCode = 'Pending';
    IF @@ROWCOUNT = 0
        THROW 50404, N'SMS purchase not found.', 1;
END
