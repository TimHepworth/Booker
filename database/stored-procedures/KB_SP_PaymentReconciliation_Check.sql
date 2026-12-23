CREATE OR ALTER PROCEDURE dbo.KB_SP_PaymentReconciliation_Check
    @TenantId  INT = NULL,
    @NowUtc    DATETIME2 (0)
AS
/*  Purpose : Stripe reconciliation (Phase 15): checks that every payment Booker recorded from Stripe has its business
              effect exactly once, and that nothing is stuck. Read only; run by the nightly worker, the admin area and
              tests. Complements KB_SP_SmsWallet_Reconcile (wallet against ledger).
    Tenancy : One business, or all (platform check).
    Result  : One row per problem: RuleCode, TenantId, EntityType, EntityId, Detail. No rows when all is well.
              Checkout.PaidWithoutPayment   a paid checkout with no appointment payment
              Payment.RefundTotalMismatch    refunded amount differs from the succeeded refunds (capped at the amount)
              Payment.StatusMismatch         status disagrees with the refunded amount
              SmsPurchase.CreditMissing      a paid SMS purchase with no purchase credit in the ledger
              SmsPurchase.CreditDuplicated   more than one purchase credit for one purchase
              SmsPurchase.CreditedUnpaid     a purchase credit for a purchase that is not paid
              SmsPurchase.RefundMismatch     credits removed differ from the ledger's refund adjustments
              Checkout.StuckPending          a checkout still pending an hour after it expired
              SmsPurchase.StuckPending       an SMS purchase pending for more than a day
              Invoice.PaidShort              an invoice marked paid with less paid than due
              Webhook.Dead                   a Stripe event that failed every attempt (platform check only:
                                             events are not stored by business)
*/
BEGIN
    SET NOCOUNT ON;

    SELECT 'Checkout.PaidWithoutPayment' AS RuleCode, c.TenantId, 'PaymentCheckout' AS EntityType,
           CAST(c.PaymentCheckoutId AS VARCHAR (64)) AS EntityId, CONCAT(c.Amount, ' ', c.CurrencyCode) AS Detail
      FROM dbo.KB_PaymentCheckouts AS c
     WHERE c.StatusCode = 'Paid' AND (@TenantId IS NULL OR c.TenantId = @TenantId)
       AND NOT EXISTS (SELECT 1 FROM dbo.KB_AppointmentPayments AS p
                        WHERE p.TenantId = c.TenantId AND (p.PaymentCheckoutId = c.PaymentCheckoutId OR p.StripePaymentIntentId = c.StripePaymentIntentId))

    UNION ALL
    SELECT 'Payment.RefundTotalMismatch', p.TenantId, 'AppointmentPayment', CAST(p.AppointmentPaymentId AS VARCHAR (64)),
           CONCAT(p.RefundedAmount, ' <> ', CASE WHEN r.Total > p.Amount THEN p.Amount ELSE r.Total END)
      FROM dbo.KB_AppointmentPayments AS p
     CROSS APPLY (SELECT ISNULL(SUM(Amount), 0) AS Total FROM dbo.KB_PaymentRefunds AS x
                   WHERE x.TenantId = p.TenantId AND x.AppointmentPaymentId = p.AppointmentPaymentId AND x.StatusCode = 'Succeeded') AS r
     WHERE (@TenantId IS NULL OR p.TenantId = @TenantId)
       AND p.RefundedAmount <> CASE WHEN r.Total > p.Amount THEN p.Amount ELSE r.Total END

    UNION ALL
    SELECT 'Payment.StatusMismatch', p.TenantId, 'AppointmentPayment', CAST(p.AppointmentPaymentId AS VARCHAR (64)),
           CONCAT(p.StatusCode, ' ', p.RefundedAmount, '/', p.Amount)
      FROM dbo.KB_AppointmentPayments AS p
     WHERE (@TenantId IS NULL OR p.TenantId = @TenantId)
       AND p.StatusCode <> CASE WHEN p.RefundedAmount >= p.Amount THEN 'Refunded' WHEN p.RefundedAmount > 0 THEN 'PartiallyRefunded' ELSE 'Succeeded' END

    UNION ALL
    SELECT CASE WHEN ISNULL(t.Entries, 0) = 0 THEN 'SmsPurchase.CreditMissing' ELSE 'SmsPurchase.CreditDuplicated' END,
           s.TenantId, 'SmsCreditPurchase', CAST(s.SmsCreditPurchaseId AS VARCHAR (64)), CONCAT(ISNULL(t.Entries, 0), ' credit entries')
      FROM dbo.KB_SmsCreditPurchases AS s
     OUTER APPLY (SELECT COUNT(*) AS Entries FROM dbo.KB_SmsCreditTransactions AS x
                   WHERE x.TenantId = s.TenantId AND x.Kind IN ('Purchase', 'AutoTopUp')
                     AND x.Reference = CAST(s.SmsCreditPurchaseId AS VARCHAR (100)) AND x.AvailableDelta = s.Credits) AS t
     WHERE (@TenantId IS NULL OR s.TenantId = @TenantId)
       AND s.StatusCode IN ('Paid', 'PartiallyRefunded', 'Refunded') AND ISNULL(t.Entries, 0) <> 1

    UNION ALL
    SELECT 'SmsPurchase.CreditedUnpaid', s.TenantId, 'SmsCreditPurchase', CAST(s.SmsCreditPurchaseId AS VARCHAR (64)), s.StatusCode
      FROM dbo.KB_SmsCreditPurchases AS s
     WHERE (@TenantId IS NULL OR s.TenantId = @TenantId)
       AND s.StatusCode IN ('Pending', 'Expired')
       AND EXISTS (SELECT 1 FROM dbo.KB_SmsCreditTransactions AS x
                    WHERE x.TenantId = s.TenantId AND x.Kind IN ('Purchase', 'AutoTopUp') AND x.Reference = CAST(s.SmsCreditPurchaseId AS VARCHAR (100)))

    UNION ALL
    SELECT 'SmsPurchase.RefundMismatch', s.TenantId, 'SmsCreditPurchase', CAST(s.SmsCreditPurchaseId AS VARCHAR (64)),
           CONCAT(s.CreditsRemoved, ' <> ', -ISNULL(r.Removed, 0))
      FROM dbo.KB_SmsCreditPurchases AS s
     OUTER APPLY (SELECT SUM(AvailableDelta) AS Removed FROM dbo.KB_SmsCreditTransactions AS x
                   WHERE x.TenantId = s.TenantId AND x.Kind = 'RefundAdjustment' AND x.Reference = CAST(s.SmsCreditPurchaseId AS VARCHAR (100))) AS r
     WHERE (@TenantId IS NULL OR s.TenantId = @TenantId)
       AND s.CreditsRemoved <> -ISNULL(r.Removed, 0)

    UNION ALL
    SELECT 'Checkout.StuckPending', c.TenantId, 'PaymentCheckout', CAST(c.PaymentCheckoutId AS VARCHAR (64)), CONVERT(VARCHAR (20), c.ExpiresUtc, 126)
      FROM dbo.KB_PaymentCheckouts AS c
     WHERE (@TenantId IS NULL OR c.TenantId = @TenantId)
       AND c.StatusCode = 'Pending' AND c.ExpiresUtc < DATEADD(HOUR, -1, @NowUtc)

    UNION ALL
    SELECT 'SmsPurchase.StuckPending', s.TenantId, 'SmsCreditPurchase', CAST(s.SmsCreditPurchaseId AS VARCHAR (64)), CONVERT(VARCHAR (20), s.CreatedUtc, 126)
      FROM dbo.KB_SmsCreditPurchases AS s
     WHERE (@TenantId IS NULL OR s.TenantId = @TenantId)
       AND s.StatusCode = 'Pending' AND s.CreatedUtc < DATEADD(DAY, -1, @NowUtc)

    UNION ALL
    SELECT 'Invoice.PaidShort', i.TenantId, 'BillingInvoice', i.StripeInvoiceId, CONCAT(i.AmountPaid, '/', i.AmountDue, ' ', i.CurrencyCode)
      FROM dbo.KB_BillingInvoices AS i
     WHERE (@TenantId IS NULL OR i.TenantId = @TenantId)
       AND i.StatusCode = 'paid' AND i.AmountPaid < i.AmountDue

    UNION ALL
    SELECT 'Webhook.Dead', CAST(NULL AS INT), 'StripeWebhookEvent', w.StripeEventId, w.EventType
      FROM dbo.KB_StripeWebhookEvents AS w
     WHERE w.ProcessingStatus = 'Dead' AND @TenantId IS NULL

    ORDER BY RuleCode, TenantId, EntityId;
END
