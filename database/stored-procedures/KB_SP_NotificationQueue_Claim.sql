CREATE OR ALTER PROCEDURE dbo.KB_SP_NotificationQueue_Claim
    @BatchSize     INT = 20,
    @LeaseSeconds  INT = 120,
    @OnlyTenantId  INT = NULL
AS
/*  Purpose : Takes the notifications that are due (new, due for a retry, or abandoned by a crashed worker), oldest
              first, and leases them to one worker.
              @OnlyTenantId limits the pass to one business (tests, support); NULL means all.
    Tenancy : Platform job; every row keeps its TenantId.
    Result  : NotificationQueueId, TenantId, Kind, Channel, Attempts.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Now DATETIME2 (0) = SYSUTCDATETIME();
    DECLARE @Claimed TABLE (NotificationQueueId BIGINT NOT NULL PRIMARY KEY);

    WITH due AS (
        SELECT TOP (CASE WHEN @BatchSize BETWEEN 1 AND 200 THEN @BatchSize ELSE 20 END) *
          FROM dbo.KB_NotificationQueue WITH (UPDLOCK, READPAST, ROWLOCK)
         WHERE ((StatusCode = 'Pending' AND ScheduledForUtc <= @Now AND NextAttemptUtc <= @Now)
             OR (StatusCode = 'Processing' AND LeaseUntilUtc <= @Now))
           AND (@OnlyTenantId IS NULL OR TenantId = @OnlyTenantId)
         ORDER BY ScheduledForUtc, NotificationQueueId)
    UPDATE due
       SET StatusCode = 'Processing', Attempts = Attempts + 1, LeaseUntilUtc = DATEADD(SECOND, @LeaseSeconds, @Now)
    OUTPUT inserted.NotificationQueueId INTO @Claimed;

    SELECT q.NotificationQueueId, q.TenantId, q.Kind, q.Channel, q.Attempts
      FROM dbo.KB_NotificationQueue AS q JOIN @Claimed AS c ON c.NotificationQueueId = q.NotificationQueueId
     ORDER BY q.ScheduledForUtc, q.NotificationQueueId;
END
