CREATE OR ALTER PROCEDURE dbo.KB_SP_PaymentCheckout_SetStatus
    @TenantId           INT,
    @PaymentCheckoutId  BIGINT,
    @StatusCode         VARCHAR (12),
    @FromStatusCode     VARCHAR (12) = 'Pending'
AS
/*  Purpose : Moves a customer payment on (Pending to Expired, Failed or Cancelled; Paid to Refunded when a late
              payment was given back), only from the state the caller saw, so two workers never both act on it.
    Tenancy : Tenant-scoped.
    Errors  : 50400 Payment.StatusInvalid.
    Result  : Changed (1 when this call moved it).
*/
BEGIN
    SET NOCOUNT ON;
    IF @StatusCode NOT IN ('Expired', 'Failed', 'Cancelled', 'Refunded')
        THROW 50400, N'Payment.StatusInvalid', 1;
    UPDATE dbo.KB_PaymentCheckouts SET StatusCode = @StatusCode, CompletedUtc = ISNULL(CompletedUtc, SYSUTCDATETIME())
     WHERE TenantId = @TenantId AND PaymentCheckoutId = @PaymentCheckoutId AND StatusCode = @FromStatusCode;
    SELECT CAST(@@ROWCOUNT AS BIT) AS Changed;
END
