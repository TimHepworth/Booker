CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsAutoTopUp_Configure
    @TenantId        INT,
    @Enabled         BIT,
    @Threshold       INT = NULL,
    @PackageCode     VARCHAR (30) = NULL,
    @MonthlyLimit    DECIMAL (10, 2) = NULL,
    @MaxPerMonth     TINYINT = NULL,
    @Notify          BIT = 1,
    @ConsentVersion  VARCHAR (20) = NULL,
    @ActorUserId     BIGINT
AS
/*  Purpose : Automatic top-up (spec §29), off by default. Switching it on records the owner's authorisation (who,
              when, which wording) and needs a saved card; switching it off takes effect at once (a payment already
              taken is kept). A pause (failed payment) is cleared by switching it on again. Audited.
    Tenancy : Tenant-scoped.
    Errors  : 50400 Sms.AutoTopUpInvalid, Sms.AutoTopUpNeedsCard, Sms.PackageUnavailable.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRAN;
    IF @Enabled = 1
    BEGIN
        IF @Threshold IS NULL OR @Threshold < 0 OR @Threshold > 100000 OR @MonthlyLimit IS NULL OR @MonthlyLimit <= 0 OR @MonthlyLimit > 10000
           OR @MaxPerMonth IS NULL OR @MaxPerMonth NOT BETWEEN 1 AND 20 OR @ConsentVersion IS NULL
            THROW 50400, N'Sms.AutoTopUpInvalid', 1;
        DECLARE @Currency CHAR (3) = (SELECT CurrencyCode FROM dbo.KB_Tenants WHERE TenantId = @TenantId);
        DECLARE @Amount DECIMAL (10, 2) = (SELECT x.Amount FROM dbo.KB_SmsCreditPackages AS p
              JOIN dbo.KB_SmsCreditPackagePrices AS x ON x.SmsCreditPackageId = p.SmsCreditPackageId AND x.IsActive = 1 AND x.CurrencyCode = @Currency
             WHERE p.Code = @PackageCode AND p.IsVisible = 1 AND p.IsAvailable = 1 AND x.StripePriceId IS NOT NULL);
        IF @Amount IS NULL
            THROW 50400, N'Sms.PackageUnavailable', 1;
        IF @Amount > @MonthlyLimit
            THROW 50400, N'Sms.AutoTopUpInvalid', 1;
        IF NOT EXISTS (SELECT 1 FROM dbo.KB_SmsSettings WHERE TenantId = @TenantId AND StripePaymentMethodId IS NOT NULL)
            THROW 50400, N'Sms.AutoTopUpNeedsCard', 1;

        UPDATE dbo.KB_SmsSettings
           SET AutoTopUpEnabled = 1, AutoTopUpThreshold = @Threshold, AutoTopUpPackageCode = @PackageCode, AutoTopUpMonthlyLimit = @MonthlyLimit,
               AutoTopUpMaxPerMonth = @MaxPerMonth, AutoTopUpNotify = ISNULL(@Notify, 1), AutoTopUpConsentUtc = SYSUTCDATETIME(),
               AutoTopUpConsentByUserId = @ActorUserId, AutoTopUpConsentVersion = @ConsentVersion, AutoTopUpPausedReason = NULL,
               ModifiedUtc = SYSUTCDATETIME(), ModifiedByUserId = @ActorUserId
         WHERE TenantId = @TenantId;
    END
    ELSE
        UPDATE dbo.KB_SmsSettings SET AutoTopUpEnabled = 0, ModifiedUtc = SYSUTCDATETIME(), ModifiedByUserId = @ActorUserId WHERE TenantId = @TenantId;

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, 'User', CASE WHEN @Enabled = 1 THEN 'Sms.AutoTopUpEnabled' ELSE 'Sms.AutoTopUpDisabled' END, 'SmsSettings',
            CAST(@TenantId AS VARCHAR (64)));
    COMMIT;
END
