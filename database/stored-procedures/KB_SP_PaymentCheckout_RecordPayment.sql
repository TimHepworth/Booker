CREATE OR ALTER PROCEDURE dbo.KB_SP_PaymentCheckout_RecordPayment
    @TenantId               INT,
    @PaymentCheckoutId      BIGINT,
    @StripePaymentIntentId  VARCHAR (100),
    @PaidUtc                DATETIME2 (0)
AS
/*  Purpose : Records a verified payment for a customer payment: one appointment payment per Stripe PaymentIntent, so
              a repeated webhook adds nothing. The checkout becomes Paid whatever state it was in (a late payment for
              a hold that was released is still money received; the caller then refunds it).
    Tenancy : Tenant-scoped.
    Errors  : 50404 not found.
    Result  : AppointmentPaymentId, IsNew, PreviousStatusCode.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRAN;

    DECLARE @Previous VARCHAR (12), @AppointmentId BIGINT, @Kind VARCHAR (10), @Amount DECIMAL (10, 2), @Currency CHAR (3),
            @Fee DECIMAL (10, 2), @Account VARCHAR (100);
    SELECT @Previous = StatusCode, @AppointmentId = AppointmentId, @Kind = Kind, @Amount = Amount, @Currency = CurrencyCode,
           @Fee = ApplicationFeeAmount, @Account = StripeAccountId
      FROM dbo.KB_PaymentCheckouts WITH (UPDLOCK, HOLDLOCK)
     WHERE TenantId = @TenantId AND PaymentCheckoutId = @PaymentCheckoutId;
    IF @Previous IS NULL
        THROW 50404, N'Payment not found.', 1;

    DECLARE @PaymentId BIGINT = (SELECT AppointmentPaymentId FROM dbo.KB_AppointmentPayments WHERE StripePaymentIntentId = @StripePaymentIntentId);
    DECLARE @IsNew BIT = 0;
    IF @PaymentId IS NULL
    BEGIN
        INSERT dbo.KB_AppointmentPayments (TenantId, AppointmentId, PaymentCheckoutId, Kind, Amount, CurrencyCode, ApplicationFeeAmount,
                                           StripeAccountId, StripePaymentIntentId, PaidUtc)
        VALUES (@TenantId, @AppointmentId, @PaymentCheckoutId, @Kind, @Amount, @Currency, @Fee, @Account, @StripePaymentIntentId, @PaidUtc);
        SET @PaymentId = SCOPE_IDENTITY();
        SET @IsNew = 1;

        UPDATE dbo.KB_PaymentCheckouts
           SET StatusCode = CASE WHEN StatusCode = 'Refunded' THEN StatusCode ELSE 'Paid' END,
               StripePaymentIntentId = @StripePaymentIntentId, CompletedUtc = ISNULL(CompletedUtc, SYSUTCDATETIME())
         WHERE TenantId = @TenantId AND PaymentCheckoutId = @PaymentCheckoutId;

        INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
        VALUES (@TenantId, NULL, 'Webhook', 'Payment.Received', 'Appointment', CAST(@AppointmentId AS VARCHAR (64)));
    END

    COMMIT;
    SELECT @PaymentId AS AppointmentPaymentId, @IsNew AS IsNew, @Previous AS PreviousStatusCode;
END
