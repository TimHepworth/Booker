CREATE OR ALTER PROCEDURE dbo.KB_SP_Tenant_GetForAdmin
    @TenantId  INT
AS
/*  Purpose : One business for the platform administrators (spec §32): its profile and industry, subscription,
              members, entitlement overrides, SMS wallet and recent subscription events.
    Tenancy : Platform (administrators only).
    Result  : 1 business (none when not found); 2 members; 3 entitlement overrides; 4 subscription events.
*/
BEGIN
    SET NOCOUNT ON;

    SELECT t.TenantId, t.PublicId, t.Slug, t.DisplayName, t.TimeZoneId, t.DefaultCulture, t.CurrencyCode, t.StatusCode,
           t.OnboardingStep, t.CreatedUtc, i.Code AS IndustryCode, dt.Code AS TemplateCode, v.VersionNumber AS TemplateVersion,
           sp.Code AS PlanCode, cp.IsFallback, s.StatusCode AS SubscriptionStatus, s.CurrentPeriodEndUtc, s.CancelAtPeriodEnd,
           s.GraceEndsUtc, s.StripeCustomerId, s.StripeSubscriptionId,
           ISNULL(w.AvailableCredits, 0) AS SmsAvailable, ISNULL(w.ReservedCredits, 0) AS SmsReserved,
           ISNULL(w.LifetimePurchased, 0) AS SmsPurchased, ISNULL(w.LifetimeConsumed, 0) AS SmsConsumed
      FROM dbo.KB_Tenants AS t
      CROSS APPLY dbo.KB_FN_TenantCurrentPlan(t.TenantId) AS cp
      JOIN dbo.KB_SubscriptionPlans AS sp ON sp.PlanId = cp.PlanId
      LEFT JOIN dbo.KB_TenantSubscriptions AS s ON s.TenantId = t.TenantId AND s.IsCurrent = 1
      LEFT JOIN dbo.KB_SmsWallets AS w ON w.TenantId = t.TenantId
      LEFT JOIN dbo.KB_Industries AS i ON i.IndustryId = t.IndustryId
      LEFT JOIN dbo.KB_DiaryTemplateVersions AS v ON v.TemplateVersionId = t.TemplateVersionId
      LEFT JOIN dbo.KB_DiaryTemplates AS dt ON dt.TemplateId = v.TemplateId
     WHERE t.TenantId = @TenantId;

    SELECT u.UserId, u.Email, u.DisplayName, r.Code AS RoleCode, tu.StatusCode
      FROM dbo.KB_TenantUsers AS tu
      JOIN dbo.KB_Users AS u ON u.UserId = tu.UserId
      JOIN dbo.KB_Roles AS r ON r.RoleId = tu.RoleId
     WHERE tu.TenantId = @TenantId
     ORDER BY r.Code, u.DisplayName;

    SELECT o.FeatureKey, f.ValueType, o.BoolValue, o.LimitValue, o.Reason, o.ExpiresUtc, o.CreatedUtc
      FROM dbo.KB_TenantEntitlementOverrides AS o
      JOIN dbo.KB_SubscriptionFeatures AS f ON f.FeatureKey = o.FeatureKey
     WHERE o.TenantId = @TenantId
     ORDER BY f.SortOrder;

    SELECT TOP (20) e.EventType, fp.Code AS FromPlanCode, tp.Code AS ToPlanCode, e.Detail, e.CreatedUtc
      FROM dbo.KB_SubscriptionEvents AS e
      LEFT JOIN dbo.KB_SubscriptionPlans AS fp ON fp.PlanId = e.FromPlanId
      LEFT JOIN dbo.KB_SubscriptionPlans AS tp ON tp.PlanId = e.ToPlanId
     WHERE e.TenantId = @TenantId
     ORDER BY e.CreatedUtc DESC, e.SubscriptionEventId DESC;
END
