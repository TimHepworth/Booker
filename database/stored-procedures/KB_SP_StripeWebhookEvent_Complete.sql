CREATE OR ALTER PROCEDURE dbo.KB_SP_StripeWebhookEvent_Complete
    @StripeWebhookEventId  BIGINT,
    @ProcessingStatus      VARCHAR (12) = 'Processed'
AS
/*  Purpose : Marks an event done: applied (Processed) or not relevant to Booker (Ignored).
    Tenancy : Platform job.
    Errors  : 50400 Stripe.StatusInvalid.
*/
BEGIN
    SET NOCOUNT ON;
    IF @ProcessingStatus NOT IN ('Processed', 'Ignored')
        THROW 50400, N'Stripe.StatusInvalid', 1;
    UPDATE dbo.KB_StripeWebhookEvents
       SET ProcessingStatus = @ProcessingStatus, ProcessedUtc = SYSUTCDATETIME(), LockedUntilUtc = NULL, LastError = NULL
     WHERE StripeWebhookEventId = @StripeWebhookEventId;
END
