CREATE OR ALTER PROCEDURE dbo.KB_SP_TenantUser_ListMembers
    @TenantId  INT
AS
/*  Purpose : Active members of a business with their display names (for linking a staff record to a user).
    Tenancy : Tenant-scoped. No email addresses or other personal details are returned.
*/
BEGIN
    SET NOCOUNT ON;

    SELECT tu.UserId, u.DisplayName
      FROM dbo.KB_TenantUsers AS tu
      JOIN dbo.KB_Users AS u ON u.UserId = tu.UserId
     WHERE tu.TenantId = @TenantId AND tu.StatusCode = 'Active'
     ORDER BY u.DisplayName, tu.UserId;
END
