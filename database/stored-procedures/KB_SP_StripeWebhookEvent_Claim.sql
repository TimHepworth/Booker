CREATE OR ALTER PROCEDURE dbo.KB_SP_StripeWebhookEvent_Claim
    @BatchSize     INT = 20,
    @LeaseSeconds  INT = 120
AS
/*  Purpose : Takes the events that are due (new, failed and due for a retry, or abandoned by a crashed worker) for
              one worker, oldest first, and leases them so that no other worker processes them at the same time.
    Tenancy : Platform job.
    Result  : StripeWebhookEventId, StripeEventId, Endpoint, StripeAccountId, EventType, ObjectType, ObjectId,
              EventCreatedUtc, Attempts.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Now DATETIME2 (0) = SYSUTCDATETIME();
    DECLARE @Claimed TABLE (StripeWebhookEventId BIGINT NOT NULL PRIMARY KEY);

    WITH due AS (
        SELECT TOP (@BatchSize) *
          FROM dbo.KB_StripeWebhookEvents WITH (UPDLOCK, READPAST, ROWLOCK)
         WHERE (ProcessingStatus IN ('Pending', 'Failed') AND NextAttemptUtc <= @Now)
            OR (ProcessingStatus = 'Processing' AND LockedUntilUtc <= @Now)
         ORDER BY EventCreatedUtc, StripeWebhookEventId)
    UPDATE due
       SET ProcessingStatus = 'Processing', Attempts = Attempts + 1, LockedUntilUtc = DATEADD(SECOND, @LeaseSeconds, @Now)
    OUTPUT inserted.StripeWebhookEventId INTO @Claimed;

    SELECT e.StripeWebhookEventId, e.StripeEventId, e.Endpoint, e.StripeAccountId, e.EventType, e.ObjectType, e.ObjectId,
           e.EventCreatedUtc, e.Attempts
      FROM dbo.KB_StripeWebhookEvents AS e JOIN @Claimed AS c ON c.StripeWebhookEventId = e.StripeWebhookEventId
     ORDER BY e.EventCreatedUtc, e.StripeWebhookEventId;
END
