CREATE OR ALTER PROCEDURE dbo.KB_SP_PaymentCheckout_SetSession
    @TenantId                 INT,
    @PaymentCheckoutId        BIGINT,
    @StripeCheckoutSessionId  VARCHAR (200)
AS
/*  Purpose : Records the Stripe Checkout session made for a payment.
    Tenancy : Tenant-scoped.
    Errors  : 50404 not found.
*/
BEGIN
    SET NOCOUNT ON;
    UPDATE dbo.KB_PaymentCheckouts SET StripeCheckoutSessionId = @StripeCheckoutSessionId
     WHERE TenantId = @TenantId AND PaymentCheckoutId = @PaymentCheckoutId AND StripeCheckoutSessionId IS NULL;
    IF @@ROWCOUNT = 0 AND NOT EXISTS (SELECT 1 FROM dbo.KB_PaymentCheckouts
                                       WHERE TenantId = @TenantId AND PaymentCheckoutId = @PaymentCheckoutId AND StripeCheckoutSessionId = @StripeCheckoutSessionId)
        THROW 50404, N'Payment not found.', 1;
END
