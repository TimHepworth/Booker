CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsBalanceNotification_EvaluateAll
    @OnlyTenantId  INT = NULL
AS
/*  Purpose : Low-balance alerts (spec §28, SMS.md §6) for every business at once. Thresholds the balance has risen
              above are re-armed; armed thresholds the balance has fallen to are disarmed and one email to the
              business is queued (never an SMS), naming the current balance. A threshold alerts once until a top-up
              re-arms it.
              @OnlyTenantId limits the pass to one business (tests, support); NULL means all.
    Tenancy : Platform job; every row keeps its TenantId.
    Result  : Queued (emails queued).
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Now DATETIME2 (3) = SYSUTCDATETIME();
    DECLARE @Fired TABLE (TenantId INT NOT NULL, Threshold INT NOT NULL);

    BEGIN TRAN;
    UPDATE n SET IsArmed = 1
      FROM dbo.KB_SmsBalanceNotifications AS n
      JOIN dbo.KB_SmsWallets AS w ON w.TenantId = n.TenantId
     WHERE n.IsArmed = 0 AND w.AvailableCredits > n.Threshold AND (@OnlyTenantId IS NULL OR n.TenantId = @OnlyTenantId);

    UPDATE n SET IsArmed = 0, LastNotifiedUtc = @Now
    OUTPUT inserted.TenantId, inserted.Threshold INTO @Fired
      FROM dbo.KB_SmsBalanceNotifications AS n
      JOIN dbo.KB_SmsWallets AS w ON w.TenantId = n.TenantId
     WHERE n.IsArmed = 1 AND w.AvailableCredits <= n.Threshold AND (@OnlyTenantId IS NULL OR n.TenantId = @OnlyTenantId);

    INSERT dbo.KB_NotificationQueue (TenantId, Kind, Channel, ScheduledForUtc, IdempotencyKey, DataJson)
    SELECT f.TenantId, 'LowBalance', 'Email', @Now,
           CONCAT('email:lowbal:', f.TenantId, ':', MIN(f.Threshold), ':', FORMAT(@Now, 'yyyyMMddHHmmssfff')),
           (SELECT MIN(f.Threshold) AS threshold, w.AvailableCredits AS credits FOR JSON PATH, WITHOUT_ARRAY_WRAPPER)
      FROM @Fired AS f
      JOIN dbo.KB_SmsWallets AS w ON w.TenantId = f.TenantId
     GROUP BY f.TenantId, w.AvailableCredits;
    DECLARE @Queued INT = @@ROWCOUNT;
    COMMIT;

    SELECT @Queued AS Queued;
END
