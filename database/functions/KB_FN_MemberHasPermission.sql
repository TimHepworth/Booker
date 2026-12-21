CREATE OR ALTER FUNCTION dbo.KB_FN_MemberHasPermission
(
    @TenantId    INT,
    @UserId      BIGINT,
    @Permission  VARCHAR (50)
)
RETURNS TABLE
AS
/*  Purpose : One row when the user is an active member of the active tenant and their role has the permission.
              Used by tenant-scoped procedures that change configuration (defence in depth: the web app checks
              the same permission first).
*/
RETURN
    SELECT 1 AS Allowed
      FROM dbo.KB_TenantUsers AS tu
      JOIN dbo.KB_Tenants AS t ON t.TenantId = tu.TenantId AND t.StatusCode = 'Active'
      JOIN dbo.KB_RolePermissions AS rp ON rp.RoleId = tu.RoleId
      JOIN dbo.KB_Permissions AS p ON p.PermissionId = rp.PermissionId AND p.Code = @Permission
     WHERE tu.TenantId = @TenantId AND tu.UserId = @UserId AND tu.StatusCode = 'Active';
