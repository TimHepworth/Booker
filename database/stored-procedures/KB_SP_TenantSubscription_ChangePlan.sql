CREATE OR ALTER PROCEDURE dbo.KB_SP_TenantSubscription_ChangePlan
    @TenantId             INT,
    @PlanCode             VARCHAR (30),
    @StatusCode           VARCHAR (20) = 'Active',
    @CurrentPeriodEndUtc  DATETIME2 (0) = NULL,
    @GraceEndsUtc         DATETIME2 (0) = NULL,
    @EventType            VARCHAR (40) = 'PlanChanged',
    @Detail               NVARCHAR (500) = NULL,
    @ActorUserId          BIGINT = NULL
AS
/*  Purpose : Makes a new current subscription for the business (the previous one becomes history) and records the
              change. Used by the platform and by tests now, and by the Stripe webhooks in Phase 10. It does not apply
              the new limits: the caller then runs KB_SP_SubscriptionLimit_Remediate.
    Tenancy : Tenant-scoped (platform operation: no member permission is checked).
    Errors  : 50404 business or plan not found; 50400 Subscription.StatusInvalid.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @PlanId SMALLINT = (SELECT PlanId FROM dbo.KB_SubscriptionPlans WHERE Code = @PlanCode AND IsActive = 1);
    IF @PlanId IS NULL
        THROW 50404, N'Plan not found.', 1;
    IF @StatusCode NOT IN ('Active', 'Trialing', 'PastDue', 'GracePeriod', 'Canceled', 'Incomplete')
        THROW 50400, N'Subscription.StatusInvalid', 1;

    BEGIN TRAN;

    DECLARE @Locked INT;
    SELECT @Locked = TenantId FROM dbo.KB_Tenants WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = @TenantId;
    IF @Locked IS NULL
        THROW 50404, N'Business not found.', 1;

    DECLARE @FromPlanId SMALLINT = (SELECT PlanId FROM dbo.KB_FN_TenantCurrentPlan(@TenantId));

    UPDATE dbo.KB_TenantSubscriptions
       SET IsCurrent = 0, ModifiedUtc = SYSUTCDATETIME()
     WHERE TenantId = @TenantId AND IsCurrent = 1;

    INSERT dbo.KB_TenantSubscriptions (TenantId, PlanId, StatusCode, CurrentPeriodEndUtc, GraceEndsUtc)
    VALUES (@TenantId, @PlanId, @StatusCode, @CurrentPeriodEndUtc, @GraceEndsUtc);

    INSERT dbo.KB_SubscriptionEvents (TenantId, EventType, FromPlanId, ToPlanId, Detail, ActorUserId)
    VALUES (@TenantId, @EventType, @FromPlanId, @PlanId, @Detail, @ActorUserId);

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, CASE WHEN @ActorUserId IS NULL THEN 'System' ELSE 'User' END, 'Subscription.Changed', 'Tenant',
            CAST(@TenantId AS VARCHAR (64)));

    COMMIT;
END
