CREATE OR ALTER PROCEDURE dbo.KB_SP_Entitlement_ListForTenant
    @TenantId  INT
AS
/*  Purpose : The business's plan and the value of every feature for it (ARCHITECTURE §9.2).
    Tenancy : Tenant-scoped.
    Result  : 1 one row: PlanId, PlanCode, IsFallback, and the current subscription's StatusCode,
                CurrentPeriodEndUtc, CancelAtPeriodEnd and GraceEndsUtc (NULL when there is none);
              2 FeatureKey, ValueType, BoolValue, LimitValue, IsOverride.
*/
BEGIN
    SET NOCOUNT ON;

    SELECT p.PlanId, sp.Code AS PlanCode, p.IsFallback, s.StatusCode, s.CurrentPeriodEndUtc, s.CancelAtPeriodEnd, s.GraceEndsUtc
      FROM dbo.KB_FN_TenantCurrentPlan(@TenantId) AS p
      JOIN dbo.KB_SubscriptionPlans AS sp ON sp.PlanId = p.PlanId
      LEFT JOIN dbo.KB_TenantSubscriptions AS s ON s.TenantId = @TenantId AND s.IsCurrent = 1;

    SELECT e.FeatureKey, e.ValueType, e.BoolValue, e.LimitValue, e.IsOverride
      FROM dbo.KB_FN_TenantEntitlements(@TenantId) AS e
      JOIN dbo.KB_SubscriptionFeatures AS f ON f.FeatureKey = e.FeatureKey
     ORDER BY f.SortOrder;
END
