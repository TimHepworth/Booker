CREATE OR ALTER PROCEDURE dbo.KB_SP_PaymentRefund_SetStripe
    @TenantId         INT,
    @PaymentRefundId  BIGINT,
    @StripeRefundId   VARCHAR (100) = NULL,
    @StatusCode       VARCHAR (20)
AS
/*  Purpose : Records Stripe's answer to a refund Booker asked for (or Failed when the request was refused), and keeps
              the payment's refunded amount in step.
    Tenancy : Tenant-scoped.
    Errors  : 50404 refund not found; 50400 Payment.StatusInvalid.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @StatusCode NOT IN ('Pending', 'Succeeded', 'Failed', 'Canceled', 'RequiresAction')
        THROW 50400, N'Payment.StatusInvalid', 1;
    BEGIN TRAN;
    DECLARE @PaymentId BIGINT;
    UPDATE dbo.KB_PaymentRefunds
       SET StripeRefundId = ISNULL(@StripeRefundId, StripeRefundId), StatusCode = @StatusCode, UpdatedUtc = SYSUTCDATETIME(),
           @PaymentId = AppointmentPaymentId
     WHERE TenantId = @TenantId AND PaymentRefundId = @PaymentRefundId;
    IF @PaymentId IS NULL
        THROW 50404, N'Refund not found.', 1;
    UPDATE p
       SET RefundedAmount = CASE WHEN r.Total > p.Amount THEN p.Amount ELSE r.Total END,
           StatusCode = CASE WHEN r.Total >= p.Amount THEN 'Refunded' WHEN r.Total > 0 THEN 'PartiallyRefunded' ELSE 'Succeeded' END
      FROM dbo.KB_AppointmentPayments AS p
     CROSS APPLY (SELECT ISNULL(SUM(Amount), 0) AS Total FROM dbo.KB_PaymentRefunds
                   WHERE TenantId = p.TenantId AND AppointmentPaymentId = p.AppointmentPaymentId AND StatusCode = 'Succeeded') AS r
     WHERE p.TenantId = @TenantId AND p.AppointmentPaymentId = @PaymentId;
    COMMIT;
END
