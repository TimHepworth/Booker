CREATE OR ALTER PROCEDURE dbo.KB_SP_Tenant_ListForAdmin
    @Search  NVARCHAR (200) = NULL,
    @Take    INT = 100
AS
/*  Purpose : Businesses for the platform administration list (spec §32), newest first, optionally filtered by name,
              booking-page address or owner email. Shows the current plan and subscription state and the SMS balance.
    Tenancy : Platform (administrators only).
*/
BEGIN
    SET NOCOUNT ON;
    DECLARE @Pattern NVARCHAR (210) = CASE WHEN NULLIF(LTRIM(RTRIM(@Search)), N'') IS NULL THEN NULL
        ELSE N'%' + REPLACE(REPLACE(REPLACE(LTRIM(RTRIM(@Search)), N'[', N'[[]'), N'%', N'[%]'), N'_', N'[_]') + N'%' END;

    SELECT TOP (@Take) t.TenantId, t.Slug, t.DisplayName, t.StatusCode, t.CurrencyCode, t.CreatedUtc,
           sp.Code AS PlanCode, s.StatusCode AS SubscriptionStatus, ISNULL(w.AvailableCredits, 0) AS SmsCredits,
           o.Email AS OwnerEmail,
           (SELECT COUNT(*) FROM dbo.KB_Appointments AS a WHERE a.TenantId = t.TenantId) AS AppointmentCount
      FROM dbo.KB_Tenants AS t
      CROSS APPLY dbo.KB_FN_TenantCurrentPlan(t.TenantId) AS cp
      JOIN dbo.KB_SubscriptionPlans AS sp ON sp.PlanId = cp.PlanId
      LEFT JOIN dbo.KB_TenantSubscriptions AS s ON s.TenantId = t.TenantId AND s.IsCurrent = 1
      LEFT JOIN dbo.KB_SmsWallets AS w ON w.TenantId = t.TenantId
      OUTER APPLY (SELECT TOP (1) u.Email FROM dbo.KB_TenantUsers AS tu
                     JOIN dbo.KB_Roles AS r ON r.RoleId = tu.RoleId AND r.Code = 'BusinessOwner'
                     JOIN dbo.KB_Users AS u ON u.UserId = tu.UserId
                    WHERE tu.TenantId = t.TenantId AND tu.StatusCode = 'Active'
                    ORDER BY tu.TenantUserId) AS o
     WHERE @Pattern IS NULL OR t.DisplayName LIKE @Pattern OR t.Slug LIKE @Pattern OR o.Email LIKE @Pattern
     ORDER BY t.CreatedUtc DESC, t.TenantId DESC;
END
