CREATE OR ALTER PROCEDURE dbo.KB_SP_StripeWebhookEvent_Receive
    @StripeEventId    VARCHAR (100),
    @Endpoint         VARCHAR (10),
    @StripeAccountId  VARCHAR (100) = NULL,
    @EventType        VARCHAR (100),
    @ObjectType       VARCHAR (50) = NULL,
    @ObjectId         VARCHAR (100) = NULL,
    @EventCreatedUtc  DATETIME2 (0),
    @ApiVersion       VARCHAR (40) = NULL
AS
/*  Purpose : Puts a verified Stripe event in the inbox. A repeated delivery of the same event changes nothing.
    Tenancy : Platform (webhook); the business is resolved when the event is processed.
    Errors  : 50400 Stripe.EndpointInvalid.
    Result  : StripeWebhookEventId, IsNew.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @Endpoint NOT IN ('Platform', 'Connect')
        THROW 50400, N'Stripe.EndpointInvalid', 1;

    DECLARE @IsNew BIT = 0;
    BEGIN TRAN;
    IF NOT EXISTS (SELECT 1 FROM dbo.KB_StripeWebhookEvents WITH (UPDLOCK, HOLDLOCK) WHERE StripeEventId = @StripeEventId)
    BEGIN
        INSERT dbo.KB_StripeWebhookEvents (StripeEventId, Endpoint, StripeAccountId, EventType, ObjectType, ObjectId, EventCreatedUtc, ApiVersion)
        VALUES (@StripeEventId, @Endpoint, @StripeAccountId, @EventType, @ObjectType, @ObjectId, @EventCreatedUtc, @ApiVersion);
        SET @IsNew = 1;
    END
    COMMIT;

    SELECT StripeWebhookEventId, @IsNew AS IsNew FROM dbo.KB_StripeWebhookEvents WHERE StripeEventId = @StripeEventId;
END
