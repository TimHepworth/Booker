CREATE OR ALTER PROCEDURE dbo.KB_SP_StaffService_SetPrice
    @TenantId       INT,
    @ActorUserId    BIGINT,
    @StaffId        INT,
    @ServiceId      INT,
    @PriceOverride  DECIMAL (19, 4) = NULL
AS
/*  Purpose : Set or clear a staff member's own price (or hourly rate) for a service they provide.
    Tenancy : Tenant-scoped. Needs Services.Manage.
    Errors  : 50400 PriceInvalid; 50403; 50404 when the staff member does not provide the service in this business.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Services.Manage'))
        THROW 50403, N'Not allowed.', 1;
    IF @PriceOverride < 0
        THROW 50400, N'PriceInvalid', 1;

    UPDATE dbo.KB_StaffServices SET PriceOverride = @PriceOverride
     WHERE TenantId = @TenantId AND StaffId = @StaffId AND ServiceId = @ServiceId;
    IF @@ROWCOUNT = 0
        THROW 50404, N'Staff member does not provide this service.', 1;

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, 'User', 'Service.StaffPriceSet', 'Service', CAST(@ServiceId AS VARCHAR (64)));
END
