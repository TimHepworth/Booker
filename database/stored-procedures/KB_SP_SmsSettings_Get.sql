CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsSettings_Get
    @TenantId  INT
AS
/*  Purpose : The business's SMS settings (spec §27–§29): which messages are sent, the sender id, automatic top-up,
              then its reminder lead times and its low-balance thresholds.
    Tenancy : Tenant-scoped.
    Result  : 1) RemindersEnabled, ConfirmationsEnabled, CancellationsEnabled, ReschedulesEnabled, SenderId,
                 AutoTopUpEnabled, AutoTopUpThreshold, AutoTopUpPackageCode, AutoTopUpMonthlyLimit, AutoTopUpMaxPerMonth,
                 AutoTopUpNotify, HasPaymentMethod, AutoTopUpConsentUtc, AutoTopUpPausedReason (no row: no settings).
              2) SmsReminderRuleId, LeadMinutes (active rules, longest first).
              3) Threshold, IsArmed (highest first).
*/
BEGIN
    SET NOCOUNT ON;
    SELECT RemindersEnabled, ConfirmationsEnabled, CancellationsEnabled, ReschedulesEnabled, SenderId, AutoTopUpEnabled, AutoTopUpThreshold,
           AutoTopUpPackageCode, AutoTopUpMonthlyLimit, AutoTopUpMaxPerMonth, AutoTopUpNotify,
           CAST(CASE WHEN StripePaymentMethodId IS NULL THEN 0 ELSE 1 END AS BIT) AS HasPaymentMethod, AutoTopUpConsentUtc, AutoTopUpPausedReason
      FROM dbo.KB_SmsSettings WHERE TenantId = @TenantId;
    SELECT SmsReminderRuleId, LeadMinutes FROM dbo.KB_SmsReminderRules WHERE TenantId = @TenantId AND IsActive = 1 ORDER BY LeadMinutes DESC;
    SELECT Threshold, IsArmed FROM dbo.KB_SmsBalanceNotifications WHERE TenantId = @TenantId ORDER BY Threshold DESC;
END
