CREATE OR ALTER PROCEDURE dbo.KB_SP_PlatformStatistics_Get
    @SinceUtc  DATETIME2 (0)
AS
/*  Purpose : Platform statistics for the administrators (spec §32), counted from the data: businesses by plan and
              status, bookings and SMS since @SinceUtc, and the items that need attention (failed webhooks and
              notifications).
    Tenancy : Platform (administrators only), aggregates across businesses.
    Result  : 1 totals; 2 businesses per plan.
*/
BEGIN
    SET NOCOUNT ON;

    SELECT
        (SELECT COUNT(*) FROM dbo.KB_Tenants) AS Businesses,
        (SELECT COUNT(*) FROM dbo.KB_Tenants WHERE StatusCode = 'Active') AS ActiveBusinesses,
        (SELECT COUNT(*) FROM dbo.KB_Tenants WHERE CreatedUtc >= @SinceUtc) AS NewBusinesses,
        (SELECT COUNT(*) FROM dbo.KB_Users) AS Users,
        (SELECT COUNT(*) FROM dbo.KB_Appointments WHERE CreatedUtc >= @SinceUtc AND StatusCode NOT IN ('Reserved', 'Cancelled')) AS Bookings,
        (SELECT COUNT(*) FROM dbo.KB_Appointments WHERE CreatedUtc >= @SinceUtc AND Source = 'Public' AND StatusCode NOT IN ('Reserved', 'Cancelled')) AS OnlineBookings,
        (SELECT COUNT(*) FROM dbo.KB_SmsMessages WHERE CreatedUtc >= @SinceUtc) AS SmsSent,
        (SELECT ISNULL(SUM(SegmentsBilled), 0) FROM dbo.KB_SmsMessages WHERE CreatedUtc >= @SinceUtc) AS SmsSegments,
        (SELECT ISNULL(SUM(AvailableCredits), 0) FROM dbo.KB_SmsWallets) AS SmsCreditsHeld,
        (SELECT COUNT(*) FROM dbo.KB_TenantSubscriptions WHERE IsCurrent = 1 AND StatusCode IN ('Active', 'Trialing')) AS PaidSubscriptions,
        (SELECT COUNT(*) FROM dbo.KB_TenantSubscriptions WHERE IsCurrent = 1 AND StatusCode IN ('PastDue', 'GracePeriod', 'Incomplete')) AS SubscriptionsAtRisk,
        (SELECT COUNT(*) FROM dbo.KB_StripeWebhookEvents WHERE ProcessingStatus IN ('Failed', 'Dead')) AS WebhookFailures,
        (SELECT COUNT(*) FROM dbo.KB_NotificationQueue WHERE StatusCode IN ('Failed', 'FailedInsufficientCredits') AND CreatedUtc >= @SinceUtc) AS NotificationFailures;

    SELECT sp.Code AS PlanCode, COUNT(*) AS Businesses
      FROM dbo.KB_Tenants AS t
      CROSS APPLY dbo.KB_FN_TenantCurrentPlan(t.TenantId) AS cp
      JOIN dbo.KB_SubscriptionPlans AS sp ON sp.PlanId = cp.PlanId
     GROUP BY sp.Code, sp.SortOrder
     ORDER BY sp.SortOrder;
END
