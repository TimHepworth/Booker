CREATE OR ALTER FUNCTION dbo.KB_FN_TenantLimitUsage
(
    @TenantId  INT
)
RETURNS TABLE
AS
/*  Purpose : What a business currently uses of each count limit (PRICING §2): active bookable staff, active
              locations and active bookable resources. Switched-off and non-bookable records stay in history and
              do not count.
    Result  : FeatureKey, UsedCount.
*/
RETURN
    SELECT 'MaximumStaff' AS FeatureKey,
           (SELECT COUNT(*) FROM dbo.KB_Staff WHERE TenantId = @TenantId AND IsActive = 1 AND IsBookable = 1) AS UsedCount
    UNION ALL
    SELECT 'MaximumLocations',
           (SELECT COUNT(*) FROM dbo.KB_Locations WHERE TenantId = @TenantId AND IsActive = 1)
    UNION ALL
    SELECT 'MaximumBookableResources',
           (SELECT COUNT(*) FROM dbo.KB_Resources WHERE TenantId = @TenantId AND IsActive = 1 AND IsBookable = 1);
