CREATE OR ALTER PROCEDURE dbo.KB_SP_AppointmentPayment_Get
    @TenantId              INT,
    @AppointmentPaymentId  BIGINT
AS
/*  Purpose : One customer payment.
    Tenancy : Tenant-scoped.
    Result  : As KB_SP_AppointmentPayment_ListForTenant (no row when not found).
*/
BEGIN
    SET NOCOUNT ON;
    SELECT p.AppointmentPaymentId, p.AppointmentId, p.Kind, p.Amount, p.RefundedAmount, p.CurrencyCode, p.StatusCode, p.PaidUtc,
           p.StripeAccountId, p.StripePaymentIntentId, a.BookingReference, a.StartUtc, a.TimeZoneId,
           cu.DisplayName AS CustomerName
      FROM dbo.KB_AppointmentPayments AS p
      JOIN dbo.KB_Appointments AS a ON a.TenantId = p.TenantId AND a.AppointmentId = p.AppointmentId
      LEFT JOIN dbo.KB_PaymentCheckouts AS c ON c.TenantId = p.TenantId AND c.PaymentCheckoutId = p.PaymentCheckoutId
      LEFT JOIN dbo.KB_Customers AS cu ON cu.TenantId = c.TenantId AND cu.CustomerId = c.CustomerId
     WHERE p.TenantId = @TenantId AND p.AppointmentPaymentId = @AppointmentPaymentId;
END
