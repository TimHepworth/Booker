CREATE OR ALTER PROCEDURE dbo.KB_SP_PaymentRefund_ApplyStripe
    @StripeAccountId        VARCHAR (100),
    @StripePaymentIntentId  VARCHAR (100),
    @StripeRefundId         VARCHAR (100),
    @Amount                 DECIMAL (10, 2),
    @StatusCode             VARCHAR (20)
AS
/*  Purpose : Applies a refund's state as just fetched from Stripe: a refund Booker asked for is updated, and one made
              in the Stripe dashboard is added, so the payment's refunded amount always matches Stripe.
    Tenancy : Resolved from the PaymentIntent on the connected account (never from user input).
    Errors  : 50400 Payment.StatusInvalid.
    Result  : TenantId, AppointmentPaymentId (no row when the payment is not one of ours).
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @StatusCode NOT IN ('Pending', 'Succeeded', 'Failed', 'Canceled', 'RequiresAction')
        THROW 50400, N'Payment.StatusInvalid', 1;

    DECLARE @TenantId INT, @PaymentId BIGINT;
    SELECT @TenantId = TenantId, @PaymentId = AppointmentPaymentId FROM dbo.KB_AppointmentPayments
     WHERE StripePaymentIntentId = @StripePaymentIntentId AND StripeAccountId = @StripeAccountId;
    IF @PaymentId IS NULL
        RETURN;

    BEGIN TRAN;
    SELECT @PaymentId = AppointmentPaymentId FROM dbo.KB_AppointmentPayments WITH (UPDLOCK, HOLDLOCK)
     WHERE TenantId = @TenantId AND AppointmentPaymentId = @PaymentId;
    UPDATE dbo.KB_PaymentRefunds SET StatusCode = @StatusCode, Amount = @Amount, UpdatedUtc = SYSUTCDATETIME()
     WHERE StripeRefundId = @StripeRefundId AND TenantId = @TenantId;
    IF @@ROWCOUNT = 0
        INSERT dbo.KB_PaymentRefunds (TenantId, AppointmentPaymentId, Amount, StripeRefundId, StatusCode, Reason, UpdatedUtc)
        VALUES (@TenantId, @PaymentId, @Amount, @StripeRefundId, @StatusCode, N'Stripe', SYSUTCDATETIME());
    UPDATE p
       SET RefundedAmount = CASE WHEN r.Total > p.Amount THEN p.Amount ELSE r.Total END,
           StatusCode = CASE WHEN r.Total >= p.Amount THEN 'Refunded' WHEN r.Total > 0 THEN 'PartiallyRefunded' ELSE 'Succeeded' END
      FROM dbo.KB_AppointmentPayments AS p
     CROSS APPLY (SELECT ISNULL(SUM(Amount), 0) AS Total FROM dbo.KB_PaymentRefunds
                   WHERE TenantId = p.TenantId AND AppointmentPaymentId = p.AppointmentPaymentId AND StatusCode = 'Succeeded') AS r
     WHERE p.TenantId = @TenantId AND p.AppointmentPaymentId = @PaymentId;
    COMMIT;
    SELECT @TenantId AS TenantId, @PaymentId AS AppointmentPaymentId;
END
