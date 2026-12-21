CREATE OR ALTER PROCEDURE dbo.KB_SP_PlatformAdministrator_Grant
    @NormalizedEmail  NVARCHAR (256)
AS
/*  Purpose : Makes an existing user a platform administrator (the migrator's --grant-platform-admin option, run by
              whoever operates the deployment). Audited. Granting twice changes nothing.
    Tenancy : Platform.
    Errors  : 50404 no user with that email.
    Result  : UserId, WasGranted (0 when the user already was an administrator).
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @UserId BIGINT = (SELECT UserId FROM dbo.KB_Users WHERE NormalizedEmail = @NormalizedEmail);
    DECLARE @RoleId INT = (SELECT RoleId FROM dbo.KB_PlatformRoles WHERE NormalizedName = N'PLATFORMADMINISTRATOR');
    IF @UserId IS NULL OR @RoleId IS NULL
        THROW 50404, N'User not found.', 1;

    BEGIN TRAN;
    DECLARE @Granted BIT = 0;
    IF NOT EXISTS (SELECT 1 FROM dbo.KB_UserPlatformRoles WITH (UPDLOCK, HOLDLOCK) WHERE UserId = @UserId AND RoleId = @RoleId)
    BEGIN
        INSERT dbo.KB_UserPlatformRoles (UserId, RoleId) VALUES (@UserId, @RoleId);
        INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
        VALUES (NULL, NULL, 'System', 'PlatformAdministrator.Granted', 'User', CAST(@UserId AS VARCHAR (64)));
        SET @Granted = 1;
    END
    COMMIT;

    SELECT @UserId AS UserId, @Granted AS WasGranted;
END
