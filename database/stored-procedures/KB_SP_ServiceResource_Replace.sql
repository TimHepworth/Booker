CREATE OR ALTER PROCEDURE dbo.KB_SP_ServiceResource_Replace
    @TenantId     INT,
    @ActorUserId  BIGINT,
    @ServiceId    INT,
    @Resources    dbo.KB_TT_IdAmount READONLY
AS
/*  Purpose : Limit a service to these resources, each with an optional price (or hourly rate). An empty list
              removes the limit: any resource of the required type can then be used.
    Tenancy : Tenant-scoped. Every id must belong to @TenantId (50404 otherwise). Needs Services.Manage.
    Errors  : 50400 PriceInvalid; 50403; 50404.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Services.Manage'))
        THROW 50403, N'Not allowed.', 1;
    IF NOT EXISTS (SELECT 1 FROM dbo.KB_Services WHERE TenantId = @TenantId AND ServiceId = @ServiceId)
        THROW 50404, N'Service not found.', 1;
    IF EXISTS (SELECT 1 FROM @Resources AS i
                WHERE NOT EXISTS (SELECT 1 FROM dbo.KB_Resources AS r WHERE r.TenantId = @TenantId AND r.ResourceId = i.Id))
        THROW 50404, N'Resource not found.', 1;
    IF EXISTS (SELECT 1 FROM @Resources WHERE Amount < 0)
        THROW 50400, N'PriceInvalid', 1;

    BEGIN TRAN;
    DELETE dbo.KB_ServiceResources WHERE TenantId = @TenantId AND ServiceId = @ServiceId;
    INSERT dbo.KB_ServiceResources (TenantId, ServiceId, ResourceId, PriceOverride)
    SELECT @TenantId, @ServiceId, Id, Amount FROM @Resources;

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, 'User', 'Service.ResourcesSet', 'Service', CAST(@ServiceId AS VARCHAR (64)));
    COMMIT;
END
