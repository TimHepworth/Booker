CREATE OR ALTER PROCEDURE dbo.KB_SP_StripeWebhookEvent_ListForAdmin
    @FailuresOnly  BIT = 1,
    @Take          INT = 100
AS
/*  Purpose : Stripe webhook events for review (spec §32), newest first: by default only those that failed or gave up.
    Tenancy : Platform (administrators only).
*/
BEGIN
    SET NOCOUNT ON;
    SELECT TOP (@Take) StripeWebhookEventId, StripeEventId, Endpoint, EventType, ObjectType, ObjectId, EventCreatedUtc, ReceivedUtc,
           ProcessingStatus, Attempts, NextAttemptUtc, LastError, ProcessedUtc
      FROM dbo.KB_StripeWebhookEvents
     WHERE @FailuresOnly = 0 OR ProcessingStatus IN ('Failed', 'Dead')
     ORDER BY ReceivedUtc DESC, StripeWebhookEventId DESC;
END
