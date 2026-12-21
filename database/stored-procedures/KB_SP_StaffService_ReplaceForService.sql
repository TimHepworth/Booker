CREATE OR ALTER PROCEDURE dbo.KB_SP_StaffService_ReplaceForService
    @TenantId     INT,
    @ActorUserId  BIGINT,
    @ServiceId    INT,
    @StaffIds     dbo.KB_TT_IdList READONLY
AS
/*  Purpose : Set which staff provide a service.
    Tenancy : Tenant-scoped. Every id must belong to @TenantId (50404 otherwise). Needs Services.Manage.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Services.Manage'))
        THROW 50403, N'Not allowed.', 1;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_Services WHERE TenantId = @TenantId AND ServiceId = @ServiceId)
        THROW 50404, N'Service not found.', 1;
    IF EXISTS (SELECT 1 FROM @StaffIds AS i
                WHERE NOT EXISTS (SELECT 1 FROM dbo.KB_Staff AS s WHERE s.TenantId = @TenantId AND s.StaffId = i.Id))
        THROW 50404, N'Staff member not found.', 1;

    BEGIN TRAN;
    -- Rows that stay keep their price override.
    DELETE ss FROM dbo.KB_StaffServices AS ss
     WHERE ss.TenantId = @TenantId AND ss.ServiceId = @ServiceId AND NOT EXISTS (SELECT 1 FROM @StaffIds AS i WHERE i.Id = ss.StaffId);
    INSERT dbo.KB_StaffServices (TenantId, StaffId, ServiceId)
    SELECT @TenantId, i.Id, @ServiceId FROM @StaffIds AS i
     WHERE NOT EXISTS (SELECT 1 FROM dbo.KB_StaffServices AS ss WHERE ss.TenantId = @TenantId AND ss.ServiceId = @ServiceId AND ss.StaffId = i.Id);
    COMMIT;
END
