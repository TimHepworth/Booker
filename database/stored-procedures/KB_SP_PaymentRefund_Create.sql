CREATE OR ALTER PROCEDURE dbo.KB_SP_PaymentRefund_Create
    @TenantId              INT,
    @AppointmentPaymentId  BIGINT,
    @Amount                DECIMAL (10, 2),
    @Reason                NVARCHAR (200) = NULL,
    @ActorUserId           BIGINT = NULL
AS
/*  Purpose : Starts a refund (before it is sent to Stripe). Refunds that are pending or done can never add up to more
              than the payment, even when two are asked for at once.
    Tenancy : Tenant-scoped.
    Errors  : 50404 payment not found; 50400 Payment.RefundInvalid, Payment.RefundTooLarge.
    Result  : PaymentRefundId.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @Amount IS NULL OR @Amount <= 0
        THROW 50400, N'Payment.RefundInvalid', 1;

    BEGIN TRAN;
    DECLARE @Paid DECIMAL (10, 2), @AppointmentId BIGINT;
    SELECT @Paid = Amount, @AppointmentId = AppointmentId FROM dbo.KB_AppointmentPayments WITH (UPDLOCK, HOLDLOCK)
     WHERE TenantId = @TenantId AND AppointmentPaymentId = @AppointmentPaymentId;
    IF @Paid IS NULL
        THROW 50404, N'Payment not found.', 1;

    DECLARE @Committed DECIMAL (10, 2) = ISNULL((SELECT SUM(Amount) FROM dbo.KB_PaymentRefunds
        WHERE TenantId = @TenantId AND AppointmentPaymentId = @AppointmentPaymentId AND StatusCode IN ('Pending', 'Succeeded', 'RequiresAction')), 0);
    IF @Committed + @Amount > @Paid
        THROW 50400, N'Payment.RefundTooLarge', 1;

    INSERT dbo.KB_PaymentRefunds (TenantId, AppointmentPaymentId, Amount, Reason, RequestedByUserId)
    VALUES (@TenantId, @AppointmentPaymentId, @Amount, @Reason, @ActorUserId);
    DECLARE @RefundId BIGINT = SCOPE_IDENTITY();

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, CASE WHEN @ActorUserId IS NULL THEN 'System' ELSE 'User' END, 'Payment.RefundRequested', 'Appointment',
            CAST(@AppointmentId AS VARCHAR (64)));
    COMMIT;

    SELECT @RefundId AS PaymentRefundId;
END
