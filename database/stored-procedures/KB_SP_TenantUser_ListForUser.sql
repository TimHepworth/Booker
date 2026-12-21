CREATE OR ALTER PROCEDURE dbo.KB_SP_TenantUser_ListForUser
    @UserId BIGINT
AS
/*  Purpose : List the businesses a user can switch to. Result: membership rows. */
BEGIN
    SET NOCOUNT ON;
    SELECT t.TenantId, t.PublicId, t.DisplayName, t.Slug, r.Code AS RoleCode
      FROM dbo.KB_TenantUsers AS tu
      JOIN dbo.KB_Tenants AS t ON t.TenantId = tu.TenantId
      JOIN dbo.KB_Roles AS r ON r.RoleId = tu.RoleId
     WHERE tu.UserId = @UserId AND tu.StatusCode = 'Active' AND t.StatusCode = 'Active'
     ORDER BY t.DisplayName;
END
