CREATE OR ALTER PROCEDURE dbo.KB_SP_SubscriptionUsage_GetSummary
    @TenantId              INT,
    @PeriodStartLocalDate  DATE
AS
/*  Purpose : The business's usage of every limit, for the dashboard and the plan page: appointments created this
              month and the current number of staff, locations and bookable resources.
    Tenancy : Tenant-scoped.
    Result  : FeatureKey, UsedCount.
*/
BEGIN
    SET NOCOUNT ON;

    SELECT 'MonthlyAppointments' AS FeatureKey,
           ISNULL((SELECT UsedCount FROM dbo.KB_SubscriptionUsage
                    WHERE TenantId = @TenantId AND FeatureKey = 'MonthlyAppointments' AND PeriodStartLocalDate = @PeriodStartLocalDate), 0) AS UsedCount
    UNION ALL
    SELECT FeatureKey, UsedCount FROM dbo.KB_FN_TenantLimitUsage(@TenantId);
END
