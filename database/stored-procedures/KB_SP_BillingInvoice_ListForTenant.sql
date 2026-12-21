CREATE OR ALTER PROCEDURE dbo.KB_SP_BillingInvoice_ListForTenant
    @TenantId  INT,
    @Top       INT = 24
AS
/*  Purpose : The business's latest invoices from the platform, newest first (billing history).
    Tenancy : Tenant-scoped.
    Result  : StripeInvoiceId, InvoiceNumber, StatusCode, AmountDue, AmountPaid, CurrencyCode, HostedInvoiceUrl,
              InvoicePdfUrl, PeriodStartUtc, PeriodEndUtc, InvoiceCreatedUtc.
*/
BEGIN
    SET NOCOUNT ON;
    SELECT TOP (@Top) StripeInvoiceId, InvoiceNumber, StatusCode, AmountDue, AmountPaid, CurrencyCode, HostedInvoiceUrl, InvoicePdfUrl,
           PeriodStartUtc, PeriodEndUtc, InvoiceCreatedUtc
      FROM dbo.KB_BillingInvoices
     WHERE TenantId = @TenantId AND StatusCode <> 'draft'
     ORDER BY InvoiceCreatedUtc DESC, BillingInvoiceId DESC;
END
