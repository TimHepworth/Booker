CREATE OR ALTER PROCEDURE dbo.KB_SP_PaymentCheckout_GetBySession
    @StripeCheckoutSessionId  VARCHAR (200)
AS
/*  Purpose : The customer payment a Stripe Checkout session belongs to (webhook processing).
    Tenancy : Resolved from the Stripe session id (never from user input).
    Result  : The payment (no row when the session is not one of ours).
*/
BEGIN
    SET NOCOUNT ON;
    SELECT c.TenantId, c.PaymentCheckoutId, c.PublicId, c.AppointmentId, c.CustomerId, c.Kind, c.Amount, c.CurrencyCode, c.ApplicationFeeAmount,
           c.StripeAccountId, c.StripeCheckoutSessionId, c.StripePaymentIntentId, c.StatusCode, c.ExpiresUtc, c.CreatedUtc, c.CompletedUtc,
           a.StatusCode AS AppointmentStatusCode
      FROM dbo.KB_PaymentCheckouts AS c JOIN dbo.KB_Appointments AS a ON a.TenantId = c.TenantId AND a.AppointmentId = c.AppointmentId
     WHERE c.StripeCheckoutSessionId = @StripeCheckoutSessionId;
END
