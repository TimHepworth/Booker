CREATE OR ALTER PROCEDURE dbo.KB_SP_SubscriptionPlanPrice_Add
    @PlanCode         VARCHAR (30),
    @CurrencyCode     CHAR (3),
    @BillingInterval  VARCHAR (5),
    @Amount           DECIMAL (10, 2),
    @StripePriceId    VARCHAR (100),
    @StripeProductId  VARCHAR (100) = NULL,
    @ActorUserId      BIGINT
AS
/*  Purpose : A new list price for a plan, currency and interval (spec §21: prices are not hard-coded). Stripe prices
              cannot be changed, so a price change is a new Stripe price created in the Stripe dashboard first; its
              id is given here. The previous active price stays, marked legacy, so existing subscribers keep it until
              they change plan; new checkouts use the new price. Audited.
    Tenancy : Platform (administrators only).
    Errors  : 50404 plan not found; 50400 Admin.PriceInvalid; 50409 Stripe price already used.
    Result  : PlanPriceId.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @PlanId SMALLINT = (SELECT PlanId FROM dbo.KB_SubscriptionPlans WHERE Code = @PlanCode);
    IF @PlanId IS NULL
        THROW 50404, N'Plan not found.', 1;
    IF @Amount IS NULL OR @Amount < 0 OR @BillingInterval NOT IN ('Month', 'Year') OR UPPER(@CurrencyCode) NOT IN ('GBP', 'EUR')
       OR NULLIF(LTRIM(RTRIM(@StripePriceId)), '') IS NULL OR @StripePriceId NOT LIKE 'price[_]%'
        THROW 50400, N'Admin.PriceInvalid', 1;

    BEGIN TRAN;
    IF EXISTS (SELECT 1 FROM dbo.KB_SubscriptionPlanPrices WITH (UPDLOCK, HOLDLOCK) WHERE StripePriceId = @StripePriceId)
        THROW 50409, N'Stripe price already used.', 1;

    DECLARE @Previous NVARCHAR (200) = (SELECT PlanPriceId AS id, Amount AS amount, StripePriceId AS stripePriceId
                                          FROM dbo.KB_SubscriptionPlanPrices WITH (UPDLOCK, HOLDLOCK)
                                         WHERE PlanId = @PlanId AND CurrencyCode = UPPER(@CurrencyCode) AND BillingInterval = @BillingInterval AND IsActive = 1
                                           FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
    UPDATE dbo.KB_SubscriptionPlanPrices SET IsActive = 0, IsLegacy = 1
     WHERE PlanId = @PlanId AND CurrencyCode = UPPER(@CurrencyCode) AND BillingInterval = @BillingInterval AND IsActive = 1;

    INSERT dbo.KB_SubscriptionPlanPrices (PlanId, CurrencyCode, BillingInterval, Amount, StripeProductId, StripePriceId)
    VALUES (@PlanId, UPPER(@CurrencyCode), @BillingInterval, @Amount, @StripeProductId, @StripePriceId);
    DECLARE @PlanPriceId INT = SCOPE_IDENTITY();

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId, DetailsJson)
    VALUES (NULL, @ActorUserId, 'PlatformAdmin', 'SubscriptionPlan.PriceAdded', 'SubscriptionPlanPrice', CAST(@PlanPriceId AS VARCHAR (64)),
            (SELECT @PlanCode AS [plan], UPPER(@CurrencyCode) AS currency, @BillingInterval AS interval, @Amount AS amount,
                    @StripePriceId AS stripePriceId, JSON_QUERY(@Previous) AS previous
               FOR JSON PATH, WITHOUT_ARRAY_WRAPPER));
    COMMIT;

    SELECT @PlanPriceId AS PlanPriceId;
END
