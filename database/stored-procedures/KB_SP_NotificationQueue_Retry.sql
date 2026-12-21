CREATE OR ALTER PROCEDURE dbo.KB_SP_NotificationQueue_Retry
    @TenantId             INT,
    @NotificationQueueId  BIGINT,
    @Error                NVARCHAR (400),
    @MaxAttempts          INT = 5
AS
/*  Purpose : A temporary failure (the provider or mail server could not be reached): tried again after 1, 2, 4 ...
              minutes, then Failed after the last attempt. A reminder is never retried past its stale time.
    Tenancy : Tenant-scoped.
    Result  : StatusCode (Pending or Failed).
*/
BEGIN
    SET NOCOUNT ON;
    DECLARE @Now DATETIME2 (0) = SYSUTCDATETIME();
    UPDATE dbo.KB_NotificationQueue
       SET StatusCode = CASE WHEN Attempts >= @MaxAttempts OR (StaleAfterUtc IS NOT NULL AND StaleAfterUtc <= @Now) THEN 'Failed' ELSE 'Pending' END,
           Reason = CASE WHEN Attempts >= @MaxAttempts OR (StaleAfterUtc IS NOT NULL AND StaleAfterUtc <= @Now) THEN 'RetriesExhausted' ELSE NULL END,
           CompletedUtc = CASE WHEN Attempts >= @MaxAttempts OR (StaleAfterUtc IS NOT NULL AND StaleAfterUtc <= @Now) THEN @Now ELSE NULL END,
           NextAttemptUtc = DATEADD(MINUTE, POWER(2, CASE WHEN Attempts > 8 THEN 8 ELSE Attempts - 1 END), @Now),
           LeaseUntilUtc = NULL, LastError = LEFT(@Error, 400)
     WHERE TenantId = @TenantId AND NotificationQueueId = @NotificationQueueId;
    SELECT StatusCode FROM dbo.KB_NotificationQueue WHERE TenantId = @TenantId AND NotificationQueueId = @NotificationQueueId;
END
