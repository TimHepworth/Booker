CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsBalanceNotification_SetThresholds
    @TenantId     INT,
    @Thresholds   VARCHAR (100),
    @ActorUserId  BIGINT
AS
/*  Purpose : Replaces the business's low-balance alert thresholds (spec §28), given as a comma-separated list of
              whole numbers (0 to 100000, at most five, duplicates ignored). Kept thresholds keep their state; new
              ones are armed only if the balance is above them, so changing the list never sends an alert by itself.
    Tenancy : Tenant-scoped.
    Errors  : 50400 Sms.ThresholdsInvalid.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @List TABLE (Threshold INT NOT NULL PRIMARY KEY);
    IF EXISTS (SELECT 1 FROM STRING_SPLIT(ISNULL(@Thresholds, ''), ',') WHERE LEN(LTRIM(RTRIM(value))) > 0
                AND (TRY_CAST(LTRIM(RTRIM(value)) AS INT) IS NULL OR TRY_CAST(LTRIM(RTRIM(value)) AS INT) NOT BETWEEN 0 AND 100000))
        THROW 50400, N'Sms.ThresholdsInvalid', 1;
    INSERT @List (Threshold)
    SELECT DISTINCT CAST(LTRIM(RTRIM(value)) AS INT) FROM STRING_SPLIT(ISNULL(@Thresholds, ''), ',') WHERE LEN(LTRIM(RTRIM(value))) > 0;
    IF (SELECT COUNT(*) FROM @List) > 5
        THROW 50400, N'Sms.ThresholdsInvalid', 1;

    BEGIN TRAN;
    DECLARE @Available INT = (SELECT AvailableCredits FROM dbo.KB_SmsWallets WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = @TenantId);
    DELETE n FROM dbo.KB_SmsBalanceNotifications AS n WHERE n.TenantId = @TenantId AND NOT EXISTS (SELECT 1 FROM @List AS l WHERE l.Threshold = n.Threshold);
    INSERT dbo.KB_SmsBalanceNotifications (TenantId, Threshold, IsArmed)
    SELECT @TenantId, l.Threshold, CASE WHEN ISNULL(@Available, 0) > l.Threshold THEN 1 ELSE 0 END
      FROM @List AS l WHERE NOT EXISTS (SELECT 1 FROM dbo.KB_SmsBalanceNotifications AS n WHERE n.TenantId = @TenantId AND n.Threshold = l.Threshold);
    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, 'User', 'Sms.ThresholdsChanged', 'SmsSettings', CAST(@TenantId AS VARCHAR (64)));
    COMMIT;
END
