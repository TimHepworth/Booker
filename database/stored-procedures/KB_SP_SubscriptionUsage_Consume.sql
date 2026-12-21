CREATE OR ALTER PROCEDURE dbo.KB_SP_SubscriptionUsage_Consume
    @TenantId              INT,
    @FeatureKey            VARCHAR (50),
    @PeriodStartLocalDate  DATE,
    @Count                 INT = 1
AS
/*  Purpose : Counts usage of a monthly limit (PRICING §4), in the caller's transaction: the booking that creates an
              appointment calls it before inserting, so the count and the booking commit or roll back together and
              simultaneous bookings are counted one after the other (the usage row is locked).
    Tenancy : Tenant-scoped.
    Errors  : 52001 with the feature key as its message when the limit would be exceeded; 50400 UnknownFeature.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_SubscriptionFeatures WHERE FeatureKey = @FeatureKey AND ValueType = 'Limit')
        THROW 50400, N'Subscription.UnknownFeature', 1;

    BEGIN TRAN;

    DECLARE @Used INT;
    SELECT @Used = UsedCount
      FROM dbo.KB_SubscriptionUsage WITH (UPDLOCK, HOLDLOCK)
     WHERE TenantId = @TenantId AND FeatureKey = @FeatureKey AND PeriodStartLocalDate = @PeriodStartLocalDate;

    IF @Used IS NULL
    BEGIN
        INSERT dbo.KB_SubscriptionUsage (TenantId, FeatureKey, PeriodStartLocalDate, UsedCount)
        VALUES (@TenantId, @FeatureKey, @PeriodStartLocalDate, 0);
        SET @Used = 0;
    END

    DECLARE @Limit INT = (SELECT LimitValue FROM dbo.KB_FN_TenantEntitlements(@TenantId) WHERE FeatureKey = @FeatureKey);
    IF @Limit IS NOT NULL AND @Used + @Count > @Limit
    BEGIN
        DECLARE @Message NVARCHAR (100) = @FeatureKey;
        THROW 52001, @Message, 1;
    END

    UPDATE dbo.KB_SubscriptionUsage
       SET UsedCount = UsedCount + @Count, ModifiedUtc = SYSUTCDATETIME()
     WHERE TenantId = @TenantId AND FeatureKey = @FeatureKey AND PeriodStartLocalDate = @PeriodStartLocalDate;

    COMMIT;
END
