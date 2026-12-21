CREATE OR ALTER PROCEDURE dbo.KB_SP_StaffTimeOff_Remove
    @TenantId        INT,
    @ActorUserId     BIGINT,
    @StaffTimeOffId  BIGINT
AS
/*  Purpose : Remove a time-off entry.
    Tenancy : Tenant-scoped. The actor needs Staff.Manage (50403 otherwise).
    Errors  : 50403, 50404.
*/
BEGIN
    SET NOCOUNT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Staff.Manage'))
        THROW 50403, N'Not allowed.', 1;

    DELETE dbo.KB_StaffTimeOff WHERE TenantId = @TenantId AND StaffTimeOffId = @StaffTimeOffId;
    IF @@ROWCOUNT = 0
        THROW 50404, N'Time off not found.', 1;
END
