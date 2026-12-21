CREATE OR ALTER PROCEDURE dbo.KB_SP_PaymentRefund_ListForPayment
    @TenantId              INT,
    @AppointmentPaymentId  BIGINT
AS
/*  Purpose : The refunds of one payment, newest first.
    Tenancy : Tenant-scoped.
    Result  : PaymentRefundId, Amount, StatusCode, Reason, CreatedUtc, UpdatedUtc.
*/
BEGIN
    SET NOCOUNT ON;
    SELECT PaymentRefundId, Amount, StatusCode, Reason, CreatedUtc, UpdatedUtc
      FROM dbo.KB_PaymentRefunds
     WHERE TenantId = @TenantId AND AppointmentPaymentId = @AppointmentPaymentId
     ORDER BY CreatedUtc DESC, PaymentRefundId DESC;
END
