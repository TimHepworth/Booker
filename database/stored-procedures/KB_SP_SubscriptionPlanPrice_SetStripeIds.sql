CREATE OR ALTER PROCEDURE dbo.KB_SP_SubscriptionPlanPrice_SetStripeIds
    @PlanCode         VARCHAR (30),
    @CurrencyCode     CHAR (3),
    @BillingInterval  VARCHAR (5),
    @StripePriceId    VARCHAR (100),
    @StripeProductId  VARCHAR (100) = NULL
AS
/*  Purpose : Links a plan's active list price to its Stripe price (from configuration at start-up). A Stripe price
              id already linked to another row is moved to this one only if that row is not active (a price change
              keeps the old row, marked legacy, for existing subscribers). Configuration only fills a price that has
              no Stripe price yet: a price a platform administrator added (with its own Stripe price) is never
              replaced by configuration (ADR-095). Result: Applied (0 when the active price already had another id).
    Tenancy : Platform.
    Errors  : 50404 price not found; 50409 Stripe price already used by another active price.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @PlanPriceId INT = (
        SELECT p.PlanPriceId FROM dbo.KB_SubscriptionPlanPrices AS p JOIN dbo.KB_SubscriptionPlans AS pl ON pl.PlanId = p.PlanId
         WHERE pl.Code = @PlanCode AND p.CurrencyCode = UPPER(@CurrencyCode) AND p.BillingInterval = @BillingInterval AND p.IsActive = 1);
    IF @PlanPriceId IS NULL
        THROW 50404, N'Price not found.', 1;

    IF EXISTS (SELECT 1 FROM dbo.KB_SubscriptionPlanPrices WHERE PlanPriceId = @PlanPriceId AND StripePriceId IS NOT NULL AND StripePriceId <> @StripePriceId)
    BEGIN
        SELECT CAST(0 AS BIT) AS Applied;
        RETURN;
    END

    BEGIN TRAN;
    IF EXISTS (SELECT 1 FROM dbo.KB_SubscriptionPlanPrices WITH (UPDLOCK, HOLDLOCK)
                WHERE StripePriceId = @StripePriceId AND PlanPriceId <> @PlanPriceId AND IsActive = 1)
        THROW 50409, N'Stripe price already used.', 1;

    UPDATE dbo.KB_SubscriptionPlanPrices SET StripePriceId = NULL
     WHERE StripePriceId = @StripePriceId AND PlanPriceId <> @PlanPriceId;
    UPDATE dbo.KB_SubscriptionPlanPrices
       SET StripePriceId = @StripePriceId, StripeProductId = ISNULL(@StripeProductId, StripeProductId)
     WHERE PlanPriceId = @PlanPriceId AND (StripePriceId IS NULL OR StripePriceId <> @StripePriceId);
    COMMIT;
    SELECT CAST(1 AS BIT) AS Applied;
END
