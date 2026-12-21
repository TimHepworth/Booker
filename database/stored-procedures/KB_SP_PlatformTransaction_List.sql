CREATE OR ALTER PROCEDURE dbo.KB_SP_PlatformTransaction_List
    @Kind  VARCHAR (20) = NULL,
    @Take  INT = 100
AS
/*  Purpose : Stripe transactions across the platform with their status (spec §32): subscription invoices, SMS credit
              purchases and customer appointment payments (taken on the businesses' own connected accounts), newest
              first. @Kind is Invoice, SmsPurchase or AppointmentPayment, or null for all.
    Tenancy : Platform (administrators only).
*/
BEGIN
    SET NOCOUNT ON;
    SELECT TOP (@Take) x.Kind, x.TenantId, t.DisplayName AS BusinessName, x.Reference, x.StatusCode, x.Amount, x.CurrencyCode,
           x.RefundedAmount, x.CreatedUtc
      FROM (
        SELECT 'Invoice' AS Kind, i.TenantId, i.StripeInvoiceId AS Reference, i.StatusCode, i.AmountDue AS Amount, i.CurrencyCode,
               CAST(0 AS DECIMAL (10, 2)) AS RefundedAmount, i.InvoiceCreatedUtc AS CreatedUtc
          FROM dbo.KB_BillingInvoices AS i
         WHERE @Kind IS NULL OR @Kind = 'Invoice'
        UNION ALL
        SELECT 'SmsPurchase', p.TenantId, ISNULL(p.StripePaymentIntentId, p.StripeCheckoutSessionId), p.StatusCode, p.Amount, p.CurrencyCode,
               p.RefundedAmount, p.CreatedUtc
          FROM dbo.KB_SmsCreditPurchases AS p
         WHERE @Kind IS NULL OR @Kind = 'SmsPurchase'
        UNION ALL
        SELECT 'AppointmentPayment', a.TenantId, a.StripePaymentIntentId, a.StatusCode, a.Amount, a.CurrencyCode, a.RefundedAmount, a.PaidUtc
          FROM dbo.KB_AppointmentPayments AS a
         WHERE @Kind IS NULL OR @Kind = 'AppointmentPayment'
      ) AS x
      JOIN dbo.KB_Tenants AS t ON t.TenantId = x.TenantId
     ORDER BY x.CreatedUtc DESC;
END
