CREATE OR ALTER PROCEDURE dbo.KB_SP_SubscriptionPlan_ListForAdmin
AS
/*  Purpose : Everything the administrators configure for subscriptions (spec §21, §32): the plans and their
              flags, the features, each plan's entitlement values, and every list price (active and legacy) with
              the number of businesses on each plan.
    Tenancy : Platform (administrators only).
    Result  : 1 plans; 2 features; 3 plan features; 4 prices.
*/
BEGIN
    SET NOCOUNT ON;

    SELECT p.PlanId, p.Code, p.SortOrder, p.IsPublic, p.IsRecommended, p.IsDefaultForNewTenants, p.IsActive,
           (SELECT COUNT(*) FROM dbo.KB_Tenants AS t CROSS APPLY dbo.KB_FN_TenantCurrentPlan(t.TenantId) AS cp
             WHERE cp.PlanId = p.PlanId) AS Businesses
      FROM dbo.KB_SubscriptionPlans AS p
     ORDER BY p.SortOrder;

    SELECT FeatureKey, ValueType, SortOrder, IsVisibleOnPricing
      FROM dbo.KB_SubscriptionFeatures
     ORDER BY SortOrder;

    SELECT pf.PlanId, pf.FeatureKey, pf.BoolValue, pf.LimitValue
      FROM dbo.KB_SubscriptionPlanFeatures AS pf;

    SELECT x.PlanPriceId, x.PlanId, x.CurrencyCode, x.BillingInterval, x.Amount, x.StripeProductId, x.StripePriceId, x.IsActive,
           x.IsLegacy, x.ValidFromUtc,
           (SELECT COUNT(*) FROM dbo.KB_TenantSubscriptions AS s WHERE s.PlanPriceId = x.PlanPriceId AND s.IsCurrent = 1) AS Subscribers
      FROM dbo.KB_SubscriptionPlanPrices AS x
     ORDER BY x.PlanId, x.CurrencyCode, x.BillingInterval, x.IsActive DESC, x.ValidFromUtc DESC;
END
