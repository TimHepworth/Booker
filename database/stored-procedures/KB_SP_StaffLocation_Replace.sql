CREATE OR ALTER PROCEDURE dbo.KB_SP_StaffLocation_Replace
    @TenantId     INT,
    @ActorUserId  BIGINT,
    @StaffId      INT,
    @LocationIds  dbo.KB_TT_IdList READONLY
AS
/*  Purpose : Set the locations a staff member works at.
    Tenancy : Tenant-scoped. Every id must belong to @TenantId (50404 otherwise). Needs Staff.Manage.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Staff.Manage'))
        THROW 50403, N'Not allowed.', 1;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_Staff WHERE TenantId = @TenantId AND StaffId = @StaffId)
        THROW 50404, N'Staff member not found.', 1;
    IF EXISTS (SELECT 1 FROM @LocationIds AS i
                WHERE NOT EXISTS (SELECT 1 FROM dbo.KB_Locations AS l WHERE l.TenantId = @TenantId AND l.LocationId = i.Id))
        THROW 50404, N'Location not found.', 1;

    BEGIN TRAN;
    DELETE dbo.KB_StaffLocations WHERE TenantId = @TenantId AND StaffId = @StaffId;
    INSERT dbo.KB_StaffLocations (TenantId, StaffId, LocationId) SELECT @TenantId, @StaffId, Id FROM @LocationIds;
    COMMIT;
END
