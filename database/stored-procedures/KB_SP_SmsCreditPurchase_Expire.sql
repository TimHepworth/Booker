CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsCreditPurchase_Expire
    @StripeCheckoutSessionId  VARCHAR (200)
AS
/*  Purpose : The Checkout session ended without payment: the purchase is closed (no credits were ever added).
    Tenancy : Resolved from the Checkout session Booker created.
    Result  : Changed (0 when not a pending SMS purchase).
*/
BEGIN
    SET NOCOUNT ON;
    UPDATE dbo.KB_SmsCreditPurchases SET StatusCode = 'Expired'
     WHERE StripeCheckoutSessionId = @StripeCheckoutSessionId AND StatusCode = 'Pending';
    SELECT CAST(@@ROWCOUNT AS BIT) AS Changed;
END
