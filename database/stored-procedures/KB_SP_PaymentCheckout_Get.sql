CREATE OR ALTER PROCEDURE dbo.KB_SP_PaymentCheckout_Get
    @TenantId           INT,
    @PaymentCheckoutId  BIGINT
AS
/*  Purpose : One customer payment and the status of its appointment.
    Tenancy : Tenant-scoped.
    Result  : The payment (no row when not found).
*/
BEGIN
    SET NOCOUNT ON;
    SELECT c.TenantId, c.PaymentCheckoutId, c.PublicId, c.AppointmentId, c.CustomerId, c.Kind, c.Amount, c.CurrencyCode, c.ApplicationFeeAmount,
           c.StripeAccountId, c.StripeCheckoutSessionId, c.StripePaymentIntentId, c.StatusCode, c.ExpiresUtc, c.CreatedUtc, c.CompletedUtc,
           a.StatusCode AS AppointmentStatusCode
      FROM dbo.KB_PaymentCheckouts AS c JOIN dbo.KB_Appointments AS a ON a.TenantId = c.TenantId AND a.AppointmentId = c.AppointmentId
     WHERE c.TenantId = @TenantId AND c.PaymentCheckoutId = @PaymentCheckoutId;
END
