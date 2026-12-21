CREATE OR ALTER PROCEDURE dbo.KB_SP_TenantUser_GetMembership
    @TenantId  INT,
    @UserId    BIGINT
AS
/*  Purpose : Resolve a user's active membership of an active tenant, for the tenant context.
    Result  : Result set 1: zero or one membership row (no row = no access).
              Result set 2: permission codes for the membership's role.
*/
BEGIN
    SET NOCOUNT ON;

    SELECT tu.TenantId, tu.TenantUserId, tu.UserId, r.Code AS RoleCode,
           t.DisplayName AS TenantDisplayName, t.Slug, t.TimeZoneId, t.DefaultCulture, t.CurrencyCode
      FROM dbo.KB_TenantUsers AS tu
      JOIN dbo.KB_Tenants AS t ON t.TenantId = tu.TenantId
      JOIN dbo.KB_Roles AS r ON r.RoleId = tu.RoleId
     WHERE tu.TenantId = @TenantId AND tu.UserId = @UserId
       AND tu.StatusCode = 'Active' AND t.StatusCode = 'Active';

    SELECT p.Code
      FROM dbo.KB_TenantUsers AS tu
      JOIN dbo.KB_Tenants AS t ON t.TenantId = tu.TenantId
      JOIN dbo.KB_RolePermissions AS rp ON rp.RoleId = tu.RoleId
      JOIN dbo.KB_Permissions AS p ON p.PermissionId = rp.PermissionId
     WHERE tu.TenantId = @TenantId AND tu.UserId = @UserId
       AND tu.StatusCode = 'Active' AND t.StatusCode = 'Active'
     ORDER BY p.Code;
END
