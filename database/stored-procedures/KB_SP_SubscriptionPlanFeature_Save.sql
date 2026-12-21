CREATE OR ALTER PROCEDURE dbo.KB_SP_SubscriptionPlanFeature_Save
    @PlanCode     VARCHAR (30),
    @FeatureKey   VARCHAR (50),
    @BoolValue    BIT = NULL,
    @LimitValue   INT = NULL,
    @ActorUserId  BIGINT
AS
/*  Purpose : Sets one plan's value for one feature (spec §21: entitlements are data, not code). A Boolean feature
              takes @BoolValue; a limit takes @LimitValue, where null means unlimited. Businesses on the plan get the
              new value as soon as their cached entitlements expire. Audited with the before and after values.
    Tenancy : Platform (administrators only).
    Errors  : 50404 plan or feature not found; 50400 Subscription.OverrideInvalid (wrong kind of value).
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @PlanId SMALLINT = (SELECT PlanId FROM dbo.KB_SubscriptionPlans WHERE Code = @PlanCode);
    DECLARE @Type VARCHAR (10) = (SELECT ValueType FROM dbo.KB_SubscriptionFeatures WHERE FeatureKey = @FeatureKey);
    IF @PlanId IS NULL OR @Type IS NULL
        THROW 50404, N'Plan or feature not found.', 1;
    IF (@Type = 'Boolean' AND (@BoolValue IS NULL OR @LimitValue IS NOT NULL)) OR (@Type = 'Limit' AND (@BoolValue IS NOT NULL OR @LimitValue < 0))
        THROW 50400, N'Subscription.OverrideInvalid', 1;

    BEGIN TRAN;
    DECLARE @Before NVARCHAR (200) = (SELECT BoolValue AS boolValue, LimitValue AS limitValue FROM dbo.KB_SubscriptionPlanFeatures WITH (UPDLOCK, HOLDLOCK)
                                       WHERE PlanId = @PlanId AND FeatureKey = @FeatureKey FOR JSON PATH, WITHOUT_ARRAY_WRAPPER, INCLUDE_NULL_VALUES);

    MERGE dbo.KB_SubscriptionPlanFeatures WITH (HOLDLOCK) AS target
    USING (SELECT @PlanId AS PlanId, @FeatureKey AS FeatureKey) AS source
       ON target.PlanId = source.PlanId AND target.FeatureKey = source.FeatureKey
    WHEN MATCHED THEN UPDATE SET BoolValue = @BoolValue, LimitValue = @LimitValue
    WHEN NOT MATCHED THEN INSERT (PlanId, FeatureKey, BoolValue, LimitValue) VALUES (@PlanId, @FeatureKey, @BoolValue, @LimitValue);

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId, DetailsJson)
    VALUES (NULL, @ActorUserId, 'PlatformAdmin', 'SubscriptionPlan.FeatureSaved', 'SubscriptionPlan', @PlanCode,
            (SELECT @FeatureKey AS feature, JSON_QUERY(@Before) AS [before], @BoolValue AS [after.boolValue], @LimitValue AS [after.limitValue]
               FOR JSON PATH, WITHOUT_ARRAY_WRAPPER, INCLUDE_NULL_VALUES));
    COMMIT;
END
