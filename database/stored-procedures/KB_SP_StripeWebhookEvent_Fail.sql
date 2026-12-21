CREATE OR ALTER PROCEDURE dbo.KB_SP_StripeWebhookEvent_Fail
    @StripeWebhookEventId  BIGINT,
    @Error                 NVARCHAR (1000),
    @MaxAttempts           INT = 8
AS
/*  Purpose : Records a failed attempt. The event is tried again after 1, 2, 4 ... minutes (at most six hours); after
              the last attempt it is Dead and waits for the platform administrators.
    Tenancy : Platform job.
*/
BEGIN
    SET NOCOUNT ON;
    UPDATE dbo.KB_StripeWebhookEvents
       SET ProcessingStatus = CASE WHEN Attempts >= @MaxAttempts THEN 'Dead' ELSE 'Failed' END,
           NextAttemptUtc = DATEADD(MINUTE, CASE WHEN Attempts >= 9 THEN 360 ELSE POWER(2, Attempts - 1) END, SYSUTCDATETIME()),
           LockedUntilUtc = NULL, LastError = LEFT(@Error, 1000)
     WHERE StripeWebhookEventId = @StripeWebhookEventId;
END
