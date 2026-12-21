CREATE OR ALTER FUNCTION dbo.KB_FN_TenantCurrentPlan
(
    @TenantId  INT
)
RETURNS TABLE
AS
/*  Purpose : The plan a business runs on now (PRICING §5): its current subscription's plan while the subscription
              is active, trialing, past due, or in its grace period; otherwise the default plan (a business that
              never subscribed, or whose subscription was cancelled, incomplete or ran out of grace).
    Result  : One row: PlanId, IsFallback (1 = the default plan stands in for a lapsed or missing subscription).
*/
RETURN
    SELECT COALESCE(s.PlanId, d.PlanId) AS PlanId,
           CAST(CASE WHEN s.PlanId IS NULL THEN 1 ELSE 0 END AS BIT) AS IsFallback
      FROM dbo.KB_SubscriptionPlans AS d
      LEFT JOIN dbo.KB_TenantSubscriptions AS s
        ON s.TenantId = @TenantId AND s.IsCurrent = 1
       AND (s.StatusCode IN ('Active', 'Trialing', 'PastDue')
            OR (s.StatusCode = 'GracePeriod' AND s.GraceEndsUtc > SYSUTCDATETIME()))
     WHERE d.IsDefaultForNewTenants = 1;
