CREATE OR ALTER PROCEDURE dbo.KB_SP_SubscriptionPlanPrice_GetForCheckout
    @PlanCode         VARCHAR (30),
    @CurrencyCode     CHAR (3),
    @BillingInterval  VARCHAR (5)
AS
/*  Purpose : The Stripe price to start a subscription to a public plan with.
    Tenancy : Platform reference data.
    Result  : PlanId, StripePriceId, Amount (no row when the plan, currency or interval is not sold online).
*/
BEGIN
    SET NOCOUNT ON;
    SELECT pl.PlanId, p.StripePriceId, p.Amount
      FROM dbo.KB_SubscriptionPlanPrices AS p JOIN dbo.KB_SubscriptionPlans AS pl ON pl.PlanId = p.PlanId
     WHERE pl.Code = @PlanCode AND pl.IsActive = 1 AND pl.IsPublic = 1 AND p.IsActive = 1 AND p.IsLegacy = 0
       AND p.CurrencyCode = UPPER(@CurrencyCode) AND p.BillingInterval = @BillingInterval
       AND p.StripePriceId IS NOT NULL AND p.Amount > 0;
END
