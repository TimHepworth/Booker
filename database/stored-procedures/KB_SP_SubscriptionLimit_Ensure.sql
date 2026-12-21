CREATE OR ALTER PROCEDURE dbo.KB_SP_SubscriptionLimit_Ensure
    @TenantId    INT,
    @FeatureKey  VARCHAR (50),
    @Adding      INT = 1
AS
/*  Purpose : Called by the procedures that add staff, locations and bookable resources, inside their own
              transaction and before they write (ARCHITECTURE §9.3). Locks the business row so two additions at the
              same moment are counted one after the other, then refuses one that would go over the limit.
    Tenancy : Tenant-scoped.
    Errors  : 52001 with the feature key as its message when the limit would be exceeded.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Locked INT;
    SELECT @Locked = TenantId FROM dbo.KB_Tenants WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = @TenantId;

    DECLARE @Limit INT = (SELECT LimitValue FROM dbo.KB_FN_TenantEntitlements(@TenantId) WHERE FeatureKey = @FeatureKey AND ValueType = 'Limit');
    IF @Limit IS NULL
        RETURN;

    DECLARE @Used INT = (SELECT UsedCount FROM dbo.KB_FN_TenantLimitUsage(@TenantId) WHERE FeatureKey = @FeatureKey);
    IF ISNULL(@Used, 0) + @Adding > @Limit
    BEGIN
        DECLARE @Message NVARCHAR (100) = @FeatureKey;
        THROW 52001, @Message, 1;
    END
END
