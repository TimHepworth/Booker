CREATE OR ALTER PROCEDURE dbo.KB_SP_PaymentCheckout_ListStale
    @BatchSize  INT = 50
AS
/*  Purpose : Customer payments still open whose hold has ended (released, expired or cancelled) or whose Checkout
              session has expired, so that the worker closes the Stripe session and no one can pay for a time that
              is no longer held.
    Tenancy : Platform job across businesses.
    Result  : TenantId, PaymentCheckoutId, StripeAccountId, StripeCheckoutSessionId, AppointmentId, AppointmentStatusCode.
*/
BEGIN
    SET NOCOUNT ON;
    SELECT TOP (@BatchSize) c.TenantId, c.PaymentCheckoutId, c.StripeAccountId, c.StripeCheckoutSessionId, c.AppointmentId,
           a.StatusCode AS AppointmentStatusCode
      FROM dbo.KB_PaymentCheckouts AS c JOIN dbo.KB_Appointments AS a ON a.TenantId = c.TenantId AND a.AppointmentId = c.AppointmentId
     WHERE c.StatusCode = 'Pending'
       AND (c.ExpiresUtc <= SYSUTCDATETIME() OR a.StatusCode <> 'Reserved' OR a.HoldExpiresUtc <= SYSUTCDATETIME())
     ORDER BY c.ExpiresUtc;
END
