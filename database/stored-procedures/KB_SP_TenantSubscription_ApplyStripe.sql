CREATE OR ALTER PROCEDURE dbo.KB_SP_TenantSubscription_ApplyStripe
    @StripeCustomerId       VARCHAR (100),
    @StripeSubscriptionId   VARCHAR (100),
    @StripePriceId          VARCHAR (100),
    @StripeStatus           VARCHAR (30),
    @CurrentPeriodStartUtc  DATETIME2 (0) = NULL,
    @CurrentPeriodEndUtc    DATETIME2 (0) = NULL,
    @CancelAtPeriodEnd      BIT = 0,
    @GraceDays              INT = 14,
    @StripeEventId          VARCHAR (100) = NULL
AS
/*  Purpose : Applies a subscription's current state, just fetched from Stripe, to the business's subscription. The
              same state applied twice changes nothing, and an older state can't arrive because the caller always
              fetches the latest. Past due starts a grace period (GraceDays) with full access; unpaid, cancelled and
              expired subscriptions end, and the business falls back to the default plan (KB_FN_TenantCurrentPlan). A
              subscription Stripe sends that is not the current one (an old one ending, or a failed attempt) is kept
              as history without replacing a live subscription. The caller applies the new limits when the plan
              changed.
    Tenancy : Resolved from the Stripe customer id (never from user input).
    Errors  : 50404 customer or price not found.
    Result  : TenantId, FromPlanId, ToPlanId, PlanChanged.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @TenantId INT = (SELECT TenantId FROM dbo.KB_StripeCustomers WHERE StripeCustomerId = @StripeCustomerId);
    IF @TenantId IS NULL
        THROW 50404, N'Stripe customer not found.', 1;

    DECLARE @PlanId SMALLINT, @PlanPriceId INT;
    SELECT @PlanId = PlanId, @PlanPriceId = PlanPriceId FROM dbo.KB_SubscriptionPlanPrices WHERE StripePriceId = @StripePriceId;
    IF @PlanId IS NULL
        THROW 50404, N'Stripe price not found.', 1;

    DECLARE @StatusCode VARCHAR (20) = CASE @StripeStatus
        WHEN 'active' THEN 'Active' WHEN 'trialing' THEN 'Trialing' WHEN 'past_due' THEN 'GracePeriod'
        WHEN 'incomplete' THEN 'Incomplete' ELSE 'Canceled' END;
    DECLARE @Now DATETIME2 (0) = SYSUTCDATETIME();

    BEGIN TRAN;

    DECLARE @Locked INT;
    SELECT @Locked = TenantId FROM dbo.KB_Tenants WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = @TenantId;

    DECLARE @FromPlanId SMALLINT = (SELECT PlanId FROM dbo.KB_FN_TenantCurrentPlan(@TenantId));
    DECLARE @RowId INT, @RowIsCurrent BIT, @RowStatus VARCHAR (20), @RowPlanId SMALLINT, @RowGrace DATETIME2 (0);
    SELECT @RowId = TenantSubscriptionId, @RowIsCurrent = IsCurrent, @RowStatus = StatusCode, @RowPlanId = PlanId, @RowGrace = GraceEndsUtc
      FROM dbo.KB_TenantSubscriptions WITH (UPDLOCK, HOLDLOCK)
     WHERE StripeSubscriptionId = @StripeSubscriptionId;

    DECLARE @Grace DATETIME2 (0) = CASE WHEN @StatusCode = 'GracePeriod' THEN ISNULL(@RowGrace, DATEADD(DAY, @GraceDays, @Now)) END;
    DECLARE @Changed BIT = 0;

    IF @RowId IS NOT NULL
    BEGIN
        IF @RowStatus <> @StatusCode OR @RowPlanId <> @PlanId SET @Changed = @RowIsCurrent;
        UPDATE dbo.KB_TenantSubscriptions
           SET PlanId = @PlanId, PlanPriceId = @PlanPriceId, StatusCode = @StatusCode, StripeCustomerId = @StripeCustomerId,
               CurrentPeriodStartUtc = ISNULL(@CurrentPeriodStartUtc, CurrentPeriodStartUtc), CurrentPeriodEndUtc = @CurrentPeriodEndUtc,
               CancelAtPeriodEnd = @CancelAtPeriodEnd, GraceEndsUtc = @Grace, LastStripeEventCreatedUtc = @Now, ModifiedUtc = @Now
         WHERE TenantSubscriptionId = @RowId;
    END
    ELSE
    BEGIN
        -- A subscription that is not live does not replace a live Stripe subscription.
        DECLARE @MakeCurrent BIT = 1;
        IF @StatusCode IN ('Canceled', 'Incomplete') AND EXISTS (
            SELECT 1 FROM dbo.KB_TenantSubscriptions
             WHERE TenantId = @TenantId AND IsCurrent = 1 AND StripeSubscriptionId IS NOT NULL
               AND (StatusCode IN ('Active', 'Trialing', 'PastDue') OR (StatusCode = 'GracePeriod' AND GraceEndsUtc > @Now)))
            SET @MakeCurrent = 0;

        IF @MakeCurrent = 1
            UPDATE dbo.KB_TenantSubscriptions SET IsCurrent = 0, ModifiedUtc = @Now WHERE TenantId = @TenantId AND IsCurrent = 1;

        INSERT dbo.KB_TenantSubscriptions (TenantId, PlanId, PlanPriceId, StatusCode, IsCurrent, StripeCustomerId, StripeSubscriptionId,
                                           CurrentPeriodStartUtc, CurrentPeriodEndUtc, CancelAtPeriodEnd, GraceEndsUtc, LastStripeEventCreatedUtc)
        VALUES (@TenantId, @PlanId, @PlanPriceId, @StatusCode, @MakeCurrent, @StripeCustomerId, @StripeSubscriptionId,
                ISNULL(@CurrentPeriodStartUtc, @Now), @CurrentPeriodEndUtc, @CancelAtPeriodEnd, @Grace, @Now);
        SET @Changed = @MakeCurrent;
    END

    DECLARE @ToPlanId SMALLINT = (SELECT PlanId FROM dbo.KB_FN_TenantCurrentPlan(@TenantId));

    IF @Changed = 1 OR @FromPlanId <> @ToPlanId
    BEGIN
        IF @StripeEventId IS NULL OR NOT EXISTS (SELECT 1 FROM dbo.KB_SubscriptionEvents WHERE StripeEventId = @StripeEventId)
            INSERT dbo.KB_SubscriptionEvents (TenantId, EventType, FromPlanId, ToPlanId, StripeEventId, Detail)
            VALUES (@TenantId, 'StripeSync', @FromPlanId, @ToPlanId, @StripeEventId, @StatusCode);

        INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
        VALUES (@TenantId, NULL, 'Webhook', 'Subscription.Changed', 'Tenant', CAST(@TenantId AS VARCHAR (64)));
    END

    COMMIT;

    SELECT @TenantId AS TenantId, @FromPlanId AS FromPlanId, @ToPlanId AS ToPlanId,
           CAST(CASE WHEN @FromPlanId <> @ToPlanId THEN 1 ELSE 0 END AS BIT) AS PlanChanged;
END
