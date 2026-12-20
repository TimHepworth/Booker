CREATE OR ALTER PROCEDURE dbo.KB_SP_UserRole_Add
    @UserId          BIGINT,
    @NormalizedName  NVARCHAR (256)
AS
/*  Purpose : Add a user to a platform role. Errors: 50404 role not found. */
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @RoleId INT = (SELECT RoleId FROM dbo.KB_PlatformRoles WHERE NormalizedName = @NormalizedName);
    IF @RoleId IS NULL THROW 50404, N'Role not found.', 1;
    IF NOT EXISTS (SELECT 1 FROM dbo.KB_UserPlatformRoles WHERE UserId = @UserId AND RoleId = @RoleId)
        INSERT dbo.KB_UserPlatformRoles (UserId, RoleId) VALUES (@UserId, @RoleId);
    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (NULL, NULL, 'System', 'PlatformRole.Added', 'User', CAST(@UserId AS VARCHAR (64)));
END
