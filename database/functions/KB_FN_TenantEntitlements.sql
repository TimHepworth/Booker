CREATE OR ALTER FUNCTION dbo.KB_FN_TenantEntitlements
(
    @TenantId  INT
)
RETURNS TABLE
AS
/*  Purpose : Every subscription feature with the business's value: an unexpired override if there is one,
              otherwise its current plan's value (KB_FN_TenantCurrentPlan). A feature the plan does not list is off
              (Boolean) or zero (Limit). LimitValue NULL = unlimited.
    Result  : FeatureKey, ValueType, BoolValue, LimitValue, IsOverride.
*/
RETURN
    SELECT f.FeatureKey,
           f.ValueType,
           CAST(CASE WHEN f.ValueType = 'Limit' THEN NULL
                     WHEN o.FeatureKey IS NOT NULL THEN COALESCE(o.BoolValue, 0)
                     ELSE COALESCE(pf.BoolValue, 0) END AS BIT) AS BoolValue,
           CASE WHEN f.ValueType = 'Boolean' THEN NULL
                WHEN o.FeatureKey IS NOT NULL THEN o.LimitValue
                WHEN pf.FeatureKey IS NULL THEN 0
                ELSE pf.LimitValue END AS LimitValue,
           CAST(CASE WHEN o.FeatureKey IS NULL THEN 0 ELSE 1 END AS BIT) AS IsOverride
      FROM dbo.KB_SubscriptionFeatures AS f
     CROSS JOIN dbo.KB_FN_TenantCurrentPlan(@TenantId) AS p
      LEFT JOIN dbo.KB_SubscriptionPlanFeatures AS pf ON pf.PlanId = p.PlanId AND pf.FeatureKey = f.FeatureKey
      LEFT JOIN dbo.KB_TenantEntitlementOverrides AS o
        ON o.TenantId = @TenantId AND o.FeatureKey = f.FeatureKey AND (o.ExpiresUtc IS NULL OR o.ExpiresUtc > SYSUTCDATETIME());
