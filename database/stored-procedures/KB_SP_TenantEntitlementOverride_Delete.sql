CREATE OR ALTER PROCEDURE dbo.KB_SP_TenantEntitlementOverride_Delete
    @TenantId     INT,
    @FeatureKey   VARCHAR (50),
    @ActorUserId  BIGINT = NULL
AS
/*  Purpose : Removes a business's own value for a feature; its plan's value applies again. Audited.
    Tenancy : Tenant-scoped (platform operation).
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    BEGIN TRAN;

    DELETE dbo.KB_TenantEntitlementOverrides WHERE TenantId = @TenantId AND FeatureKey = @FeatureKey;
    IF @@ROWCOUNT > 0
    BEGIN
        INSERT dbo.KB_SubscriptionEvents (TenantId, EventType, Detail, ActorUserId)
        VALUES (@TenantId, 'OverrideRemoved', @FeatureKey, @ActorUserId);

        INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
        VALUES (@TenantId, @ActorUserId, CASE WHEN @ActorUserId IS NULL THEN 'System' ELSE 'User' END, 'Entitlement.OverrideRemoved', 'Feature', @FeatureKey);
    END

    COMMIT;
END
