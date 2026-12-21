CREATE OR ALTER PROCEDURE dbo.KB_SP_ResourceClosure_Remove
    @TenantId           INT,
    @ActorUserId        BIGINT,
    @ResourceClosureId  BIGINT
AS
/*  Purpose : Remove a resource closure.
    Tenancy : Tenant-scoped. Needs Resources.Manage.
    Errors  : 50403, 50404.
*/
BEGIN
    SET NOCOUNT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Resources.Manage'))
        THROW 50403, N'Not allowed.', 1;

    DELETE dbo.KB_ResourceClosures WHERE TenantId = @TenantId AND ResourceClosureId = @ResourceClosureId;
    IF @@ROWCOUNT = 0
        THROW 50404, N'Closure not found.', 1;
END
