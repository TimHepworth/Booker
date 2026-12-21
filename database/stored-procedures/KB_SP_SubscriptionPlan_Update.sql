CREATE OR ALTER PROCEDURE dbo.KB_SP_SubscriptionPlan_Update
    @PlanCode                VARCHAR (30),
    @SortOrder               SMALLINT,
    @IsPublic                BIT,
    @IsRecommended           BIT,
    @IsDefaultForNewTenants  BIT,
    @ActorUserId             BIGINT
AS
/*  Purpose : Changes how a plan is offered (spec §21: order, visibility, recommended, default for new businesses).
              Exactly one plan is the default for new businesses and at most one is recommended, so choosing one
              clears the others. The default plan must be public and free of a price requirement: it is the plan a
              business falls back to. Audited with the before and after values.
    Tenancy : Platform (administrators only).
    Errors  : 50404 plan not found; 50400 Admin.DefaultPlanRequired (the only default plan cannot stop being it).
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRAN;

    DECLARE @PlanId SMALLINT, @Before NVARCHAR (400);
    SELECT @PlanId = PlanId,
           @Before = (SELECT SortOrder, IsPublic, IsRecommended, IsDefaultForNewTenants FOR JSON PATH, WITHOUT_ARRAY_WRAPPER)
      FROM dbo.KB_SubscriptionPlans WITH (UPDLOCK, HOLDLOCK)
     WHERE Code = @PlanCode;
    IF @PlanId IS NULL
        THROW 50404, N'Plan not found.', 1;
    IF @IsDefaultForNewTenants = 0 AND NOT EXISTS (SELECT 1 FROM dbo.KB_SubscriptionPlans WHERE IsDefaultForNewTenants = 1 AND PlanId <> @PlanId)
        THROW 50400, N'Admin.DefaultPlanRequired', 1;

    IF @IsDefaultForNewTenants = 1
        UPDATE dbo.KB_SubscriptionPlans SET IsDefaultForNewTenants = 0 WHERE PlanId <> @PlanId AND IsDefaultForNewTenants = 1;
    IF @IsRecommended = 1
        UPDATE dbo.KB_SubscriptionPlans SET IsRecommended = 0 WHERE PlanId <> @PlanId AND IsRecommended = 1;

    UPDATE dbo.KB_SubscriptionPlans
       SET SortOrder = @SortOrder, IsPublic = @IsPublic, IsRecommended = @IsRecommended, IsDefaultForNewTenants = @IsDefaultForNewTenants
     WHERE PlanId = @PlanId;

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId, DetailsJson)
    VALUES (NULL, @ActorUserId, 'PlatformAdmin', 'SubscriptionPlan.Updated', 'SubscriptionPlan', @PlanCode,
            (SELECT JSON_QUERY(@Before) AS [before], @SortOrder AS [after.sortOrder], @IsPublic AS [after.isPublic],
                    @IsRecommended AS [after.isRecommended], @IsDefaultForNewTenants AS [after.isDefault]
               FOR JSON PATH, WITHOUT_ARRAY_WRAPPER));
    COMMIT;
END
