CREATE OR ALTER PROCEDURE dbo.KB_SP_AppointmentPayment_ListForTenant
    @TenantId  INT,
    @Top       INT = 50
AS
/*  Purpose : The business's latest customer payments, newest first.
    Tenancy : Tenant-scoped.
    Result  : AppointmentPaymentId, AppointmentId, Kind, Amount, RefundedAmount, CurrencyCode, StatusCode, PaidUtc,
              StripeAccountId, StripePaymentIntentId, BookingReference, StartUtc, TimeZoneId, CustomerName.
*/
BEGIN
    SET NOCOUNT ON;
    SELECT TOP (@Top) p.AppointmentPaymentId, p.AppointmentId, p.Kind, p.Amount, p.RefundedAmount, p.CurrencyCode, p.StatusCode, p.PaidUtc,
           p.StripeAccountId, p.StripePaymentIntentId, a.BookingReference, a.StartUtc, a.TimeZoneId,
           cu.DisplayName AS CustomerName
      FROM dbo.KB_AppointmentPayments AS p
      JOIN dbo.KB_Appointments AS a ON a.TenantId = p.TenantId AND a.AppointmentId = p.AppointmentId
      LEFT JOIN dbo.KB_PaymentCheckouts AS c ON c.TenantId = p.TenantId AND c.PaymentCheckoutId = p.PaymentCheckoutId
      LEFT JOIN dbo.KB_Customers AS cu ON cu.TenantId = c.TenantId AND cu.CustomerId = c.CustomerId
     WHERE p.TenantId = @TenantId
     ORDER BY p.PaidUtc DESC, p.AppointmentPaymentId DESC;
END
