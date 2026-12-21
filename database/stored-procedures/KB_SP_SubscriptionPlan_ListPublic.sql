CREATE OR ALTER PROCEDURE dbo.KB_SP_SubscriptionPlan_ListPublic
AS
/*  Purpose : The pricing page (PRICING §6): public plans, their active list prices and what each includes.
    Tenancy : Platform (read-only reference data).
    Result  : 1 PlanId, Code, SortOrder, IsRecommended;
              2 PlanId, CurrencyCode, BillingInterval, Amount;
              3 PlanId, FeatureKey, ValueType, SortOrder, BoolValue, LimitValue (features shown on pricing only).
*/
BEGIN
    SET NOCOUNT ON;

    SELECT PlanId, Code, SortOrder, IsRecommended
      FROM dbo.KB_SubscriptionPlans
     WHERE IsPublic = 1 AND IsActive = 1
     ORDER BY SortOrder;

    SELECT pr.PlanId, pr.CurrencyCode, pr.BillingInterval, pr.Amount
      FROM dbo.KB_SubscriptionPlanPrices AS pr
      JOIN dbo.KB_SubscriptionPlans AS p ON p.PlanId = pr.PlanId AND p.IsPublic = 1 AND p.IsActive = 1
     WHERE pr.IsActive = 1 AND pr.IsLegacy = 0
     ORDER BY pr.PlanId, pr.CurrencyCode, pr.BillingInterval;

    SELECT pf.PlanId, f.FeatureKey, f.ValueType, f.SortOrder, pf.BoolValue, pf.LimitValue
      FROM dbo.KB_SubscriptionPlanFeatures AS pf
      JOIN dbo.KB_SubscriptionFeatures AS f ON f.FeatureKey = pf.FeatureKey AND f.IsVisibleOnPricing = 1
      JOIN dbo.KB_SubscriptionPlans AS p ON p.PlanId = pf.PlanId AND p.IsPublic = 1 AND p.IsActive = 1
     ORDER BY f.SortOrder, pf.PlanId;
END
