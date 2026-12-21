CREATE OR ALTER PROCEDURE dbo.KB_SP_SubscriptionLimit_Remediate
    @TenantId     INT,
    @ActorUserId  BIGINT = NULL
AS
/*  Purpose : After a downgrade, or when a lapsed subscription falls back to the default plan, keeps the business
              within its staff and resource limits without deleting anything (PRICING §5, ADR-069): the first staff
              members and resources in the business's own order stay bookable, the others stop taking new bookings
              but keep their appointments, history and settings. The owner can then choose differently.
              Locations over the limit are left as they are; adding or switching one on is refused.
    Tenancy : Tenant-scoped.
    Result  : FeatureKey, ChangedCount (the records made not bookable).
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Changed TABLE (FeatureKey VARCHAR (50), EntityType VARCHAR (30), EntityId INT);

    BEGIN TRAN;

    DECLARE @Locked INT;
    SELECT @Locked = TenantId FROM dbo.KB_Tenants WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = @TenantId;

    DECLARE @StaffLimit INT = (SELECT LimitValue FROM dbo.KB_FN_TenantEntitlements(@TenantId) WHERE FeatureKey = 'MaximumStaff');
    DECLARE @ResourceLimit INT = (SELECT LimitValue FROM dbo.KB_FN_TenantEntitlements(@TenantId) WHERE FeatureKey = 'MaximumBookableResources');

    IF @StaffLimit IS NOT NULL
        WITH ranked AS
        (
            SELECT StaffId, IsBookable, ModifiedUtc, ModifiedByUserId,
                   ROW_NUMBER() OVER (ORDER BY SortOrder, StaffId) AS Position
              FROM dbo.KB_Staff
             WHERE TenantId = @TenantId AND IsActive = 1 AND IsBookable = 1
        )
        UPDATE ranked
           SET IsBookable = 0, ModifiedUtc = SYSUTCDATETIME(), ModifiedByUserId = @ActorUserId
        OUTPUT 'MaximumStaff', 'Staff', inserted.StaffId INTO @Changed
         WHERE Position > @StaffLimit;

    IF @ResourceLimit IS NOT NULL
        WITH ranked AS
        (
            SELECT ResourceId, IsBookable, ModifiedUtc, ModifiedByUserId,
                   ROW_NUMBER() OVER (ORDER BY SortOrder, ResourceId) AS Position
              FROM dbo.KB_Resources
             WHERE TenantId = @TenantId AND IsActive = 1 AND IsBookable = 1
        )
        UPDATE ranked
           SET IsBookable = 0, ModifiedUtc = SYSUTCDATETIME(), ModifiedByUserId = @ActorUserId
        OUTPUT 'MaximumBookableResources', 'Resource', inserted.ResourceId INTO @Changed
         WHERE Position > @ResourceLimit;

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    SELECT @TenantId, @ActorUserId, CASE WHEN @ActorUserId IS NULL THEN 'System' ELSE 'User' END,
           c.EntityType + '.MadeUnbookableByPlan', c.EntityType, CAST(c.EntityId AS VARCHAR (64))
      FROM @Changed AS c;

    IF EXISTS (SELECT 1 FROM @Changed)
        INSERT dbo.KB_SubscriptionEvents (TenantId, EventType, Detail, ActorUserId)
        SELECT @TenantId, 'LimitsApplied', CONCAT(N'Staff: ', SUM(CASE WHEN FeatureKey = 'MaximumStaff' THEN 1 ELSE 0 END),
               N'; resources: ', SUM(CASE WHEN FeatureKey = 'MaximumBookableResources' THEN 1 ELSE 0 END)), @ActorUserId
          FROM @Changed;

    COMMIT;

    SELECT f.FeatureKey, COUNT(c.EntityId) AS ChangedCount
      FROM (VALUES ('MaximumStaff'), ('MaximumBookableResources')) AS f (FeatureKey)
      LEFT JOIN @Changed AS c ON c.FeatureKey = f.FeatureKey
     GROUP BY f.FeatureKey;
END
