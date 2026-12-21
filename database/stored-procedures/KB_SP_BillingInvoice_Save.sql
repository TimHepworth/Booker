CREATE OR ALTER PROCEDURE dbo.KB_SP_BillingInvoice_Save
    @StripeCustomerId   VARCHAR (100),
    @StripeInvoiceId    VARCHAR (100),
    @InvoiceNumber      VARCHAR (100) = NULL,
    @StatusCode         VARCHAR (20),
    @AmountDue          DECIMAL (10, 2),
    @AmountPaid         DECIMAL (10, 2),
    @CurrencyCode       CHAR (3),
    @HostedInvoiceUrl   NVARCHAR (500) = NULL,
    @InvoicePdfUrl      NVARCHAR (500) = NULL,
    @PeriodStartUtc     DATETIME2 (0) = NULL,
    @PeriodEndUtc       DATETIME2 (0) = NULL,
    @InvoiceCreatedUtc  DATETIME2 (0)
AS
/*  Purpose : Adds or updates one of the platform's invoices to a business, as just fetched from Stripe.
    Tenancy : Resolved from the Stripe customer id (never from user input).
    Errors  : 50404 customer not found.
    Result  : TenantId.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @TenantId INT = (SELECT TenantId FROM dbo.KB_StripeCustomers WHERE StripeCustomerId = @StripeCustomerId);
    IF @TenantId IS NULL
        THROW 50404, N'Stripe customer not found.', 1;

    MERGE dbo.KB_BillingInvoices WITH (HOLDLOCK) AS target
    USING (SELECT @StripeInvoiceId AS StripeInvoiceId) AS source ON target.StripeInvoiceId = source.StripeInvoiceId
    WHEN MATCHED THEN UPDATE SET InvoiceNumber = @InvoiceNumber, StatusCode = @StatusCode, AmountDue = @AmountDue, AmountPaid = @AmountPaid,
         CurrencyCode = UPPER(@CurrencyCode), HostedInvoiceUrl = @HostedInvoiceUrl, InvoicePdfUrl = @InvoicePdfUrl,
         PeriodStartUtc = @PeriodStartUtc, PeriodEndUtc = @PeriodEndUtc, UpdatedUtc = SYSUTCDATETIME()
    WHEN NOT MATCHED THEN INSERT (TenantId, StripeInvoiceId, InvoiceNumber, StatusCode, AmountDue, AmountPaid, CurrencyCode, HostedInvoiceUrl,
         InvoicePdfUrl, PeriodStartUtc, PeriodEndUtc, InvoiceCreatedUtc)
         VALUES (@TenantId, @StripeInvoiceId, @InvoiceNumber, @StatusCode, @AmountDue, @AmountPaid, UPPER(@CurrencyCode), @HostedInvoiceUrl,
         @InvoicePdfUrl, @PeriodStartUtc, @PeriodEndUtc, @InvoiceCreatedUtc);

    SELECT @TenantId AS TenantId;
END
