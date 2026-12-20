CREATE OR ALTER PROCEDURE dbo.KB_SP_UserRole_Remove
    @UserId          BIGINT,
    @NormalizedName  NVARCHAR (256)
AS
/*  Purpose : Remove a user from a platform role. */
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DELETE ur
      FROM dbo.KB_UserPlatformRoles AS ur
      JOIN dbo.KB_PlatformRoles AS r ON r.RoleId = ur.RoleId
     WHERE ur.UserId = @UserId AND r.NormalizedName = @NormalizedName;
    IF @@ROWCOUNT > 0
        INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
        VALUES (NULL, NULL, 'System', 'PlatformRole.Removed', 'User', CAST(@UserId AS VARCHAR (64)));
END
