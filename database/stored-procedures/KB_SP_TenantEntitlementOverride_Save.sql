CREATE OR ALTER PROCEDURE dbo.KB_SP_TenantEntitlementOverride_Save
    @TenantId     INT,
    @FeatureKey   VARCHAR (50),
    @BoolValue    BIT = NULL,
    @LimitValue   INT = NULL,
    @Reason       NVARCHAR (500),
    @ExpiresUtc   DATETIME2 (0) = NULL,
    @ActorUserId  BIGINT = NULL
AS
/*  Purpose : Gives one business its own value for a feature (grandfathering, support goodwill), audited.
    Tenancy : Tenant-scoped (platform operation).
    Errors  : 50404 feature not found; 50400 Subscription.OverrideInvalid.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Type VARCHAR (10) = (SELECT ValueType FROM dbo.KB_SubscriptionFeatures WHERE FeatureKey = @FeatureKey);
    IF @Type IS NULL
        THROW 50404, N'Feature not found.', 1;
    IF (@Type = 'Boolean' AND (@BoolValue IS NULL OR @LimitValue IS NOT NULL)) OR (@Type = 'Limit' AND @BoolValue IS NOT NULL)
       OR LEN(LTRIM(RTRIM(ISNULL(@Reason, N'')))) = 0
        THROW 50400, N'Subscription.OverrideInvalid', 1;

    BEGIN TRAN;

    MERGE dbo.KB_TenantEntitlementOverrides WITH (HOLDLOCK) AS target
    USING (SELECT @TenantId AS TenantId, @FeatureKey AS FeatureKey) AS source
       ON target.TenantId = source.TenantId AND target.FeatureKey = source.FeatureKey
    WHEN MATCHED THEN UPDATE SET BoolValue = @BoolValue, LimitValue = @LimitValue, Reason = @Reason, ExpiresUtc = @ExpiresUtc,
                                 CreatedByUserId = @ActorUserId, CreatedUtc = SYSUTCDATETIME()
    WHEN NOT MATCHED THEN INSERT (TenantId, FeatureKey, BoolValue, LimitValue, Reason, ExpiresUtc, CreatedByUserId)
         VALUES (@TenantId, @FeatureKey, @BoolValue, @LimitValue, @Reason, @ExpiresUtc, @ActorUserId);

    INSERT dbo.KB_SubscriptionEvents (TenantId, EventType, Detail, ActorUserId)
    VALUES (@TenantId, 'OverrideSaved', CONCAT(@FeatureKey, N': ', @Reason), @ActorUserId);

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, CASE WHEN @ActorUserId IS NULL THEN 'System' ELSE 'User' END, 'Entitlement.OverrideSaved', 'Feature', @FeatureKey);

    COMMIT;
END
