CREATE OR ALTER PROCEDURE dbo.KB_SP_TenantTemplateOverride_Set
    @TenantId      INT,
    @ActorUserId   BIGINT,
    @OverridePath  VARCHAR (200),
    @ValueJson     NVARCHAR (400) = NULL
AS
/*  Purpose : Save (or with a null value, remove) one business override of a template setting. The application
              has already checked that the template allows this path and that the result is valid.
    Tenancy : Tenant-scoped. The actor needs Business.Manage (50403 otherwise).
    Errors  : 50400 TemplateNotApplied, 50403.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Business.Manage'))
        THROW 50403, N'Not allowed to manage this business.', 1;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_Tenants WHERE TenantId = @TenantId AND TemplateVersionId IS NOT NULL)
        THROW 50400, N'TemplateNotApplied', 1;

    BEGIN TRAN;

    IF @ValueJson IS NULL
        DELETE dbo.KB_TenantTemplateOverrides WHERE TenantId = @TenantId AND OverridePath = @OverridePath;
    ELSE
        MERGE dbo.KB_TenantTemplateOverrides AS target
        USING (SELECT @TenantId AS TenantId, @OverridePath AS OverridePath) AS source
           ON target.TenantId = source.TenantId AND target.OverridePath = source.OverridePath
        WHEN MATCHED THEN UPDATE SET ValueJson = @ValueJson, ModifiedUtc = SYSUTCDATETIME(), ModifiedByUserId = @ActorUserId
        WHEN NOT MATCHED THEN INSERT (TenantId, OverridePath, ValueJson, ModifiedByUserId) VALUES (@TenantId, @OverridePath, @ValueJson, @ActorUserId);

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId, DetailsJson)
    VALUES (@TenantId, @ActorUserId, 'User', 'Tenant.TemplateOverrideSet', 'TemplateOverride', @OverridePath,
            (SELECT @OverridePath AS path, @ValueJson AS value FOR JSON PATH, WITHOUT_ARRAY_WRAPPER));

    COMMIT;
END
