CREATE OR ALTER PROCEDURE dbo.KB_SP_LocationClosure_Remove
    @TenantId           INT,
    @ActorUserId        BIGINT,
    @LocationClosureId  BIGINT
AS
/*  Purpose : Remove a location closure.
    Tenancy : Tenant-scoped. The actor needs Business.Manage (50403 otherwise).
    Errors  : 50403, 50404.
*/
BEGIN
    SET NOCOUNT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Business.Manage'))
        THROW 50403, N'Not allowed.', 1;

    DELETE dbo.KB_LocationClosures WHERE TenantId = @TenantId AND LocationClosureId = @LocationClosureId;
    IF @@ROWCOUNT = 0
        THROW 50404, N'Closure not found.', 1;
END
