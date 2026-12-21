CREATE OR ALTER PROCEDURE dbo.KB_SP_PaymentCheckout_Create
    @TenantId              INT,
    @AppointmentId         BIGINT,
    @CustomerId            BIGINT,
    @Kind                  VARCHAR (10),
    @Amount                DECIMAL (10, 2),
    @CurrencyCode          CHAR (3),
    @ApplicationFeeAmount  DECIMAL (10, 2) = 0,
    @StripeAccountId       VARCHAR (100),
    @ExpiresUtc            DATETIME2 (0)
AS
/*  Purpose : Starts a customer payment for a held appointment (before the Stripe Checkout session is made).
    Tenancy : Tenant-scoped; the appointment and customer must belong to the business.
    Errors  : 50404 appointment or customer not found; 50400 Payment.NotReserved (the appointment is not held),
              Payment.AmountInvalid.
    Result  : PaymentCheckoutId, PublicId.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @Amount <= 0 OR @ApplicationFeeAmount < 0 OR @ApplicationFeeAmount > @Amount OR @Kind NOT IN ('Deposit', 'Full')
        THROW 50400, N'Payment.AmountInvalid', 1;
    IF NOT EXISTS (SELECT 1 FROM dbo.KB_Customers WHERE TenantId = @TenantId AND CustomerId = @CustomerId)
        THROW 50404, N'Customer not found.', 1;

    DECLARE @Status VARCHAR (20) = (SELECT StatusCode FROM dbo.KB_Appointments WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId);
    IF @Status IS NULL
        THROW 50404, N'Appointment not found.', 1;
    IF @Status <> 'Reserved'
        THROW 50400, N'Payment.NotReserved', 1;

    DECLARE @Out TABLE (PaymentCheckoutId BIGINT, PublicId UNIQUEIDENTIFIER);
    INSERT dbo.KB_PaymentCheckouts (TenantId, AppointmentId, CustomerId, Kind, Amount, CurrencyCode, ApplicationFeeAmount, StripeAccountId, ExpiresUtc)
    OUTPUT inserted.PaymentCheckoutId, inserted.PublicId INTO @Out
    VALUES (@TenantId, @AppointmentId, @CustomerId, @Kind, @Amount, UPPER(@CurrencyCode), @ApplicationFeeAmount, @StripeAccountId, @ExpiresUtc);
    SELECT PaymentCheckoutId, PublicId FROM @Out;
END
