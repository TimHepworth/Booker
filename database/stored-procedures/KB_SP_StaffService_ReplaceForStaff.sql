CREATE OR ALTER PROCEDURE dbo.KB_SP_StaffService_ReplaceForStaff
    @TenantId     INT,
    @ActorUserId  BIGINT,
    @StaffId      INT,
    @ServiceIds   dbo.KB_TT_IdList READONLY
AS
/*  Purpose : Set which services a staff member provides.
    Tenancy : Tenant-scoped. Every id must belong to @TenantId (50404 otherwise). Needs Staff.Manage.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Staff.Manage'))
        THROW 50403, N'Not allowed.', 1;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_Staff WHERE TenantId = @TenantId AND StaffId = @StaffId)
        THROW 50404, N'Staff member not found.', 1;
    IF EXISTS (SELECT 1 FROM @ServiceIds AS i
                WHERE NOT EXISTS (SELECT 1 FROM dbo.KB_Services AS s WHERE s.TenantId = @TenantId AND s.ServiceId = i.Id))
        THROW 50404, N'Service not found.', 1;

    BEGIN TRAN;
    -- Rows that stay keep their price override.
    DELETE ss FROM dbo.KB_StaffServices AS ss
     WHERE ss.TenantId = @TenantId AND ss.StaffId = @StaffId AND NOT EXISTS (SELECT 1 FROM @ServiceIds AS i WHERE i.Id = ss.ServiceId);
    INSERT dbo.KB_StaffServices (TenantId, StaffId, ServiceId)
    SELECT @TenantId, @StaffId, i.Id FROM @ServiceIds AS i
     WHERE NOT EXISTS (SELECT 1 FROM dbo.KB_StaffServices AS ss WHERE ss.TenantId = @TenantId AND ss.StaffId = @StaffId AND ss.ServiceId = i.Id);
    COMMIT;
END
