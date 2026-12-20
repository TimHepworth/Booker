CREATE OR ALTER PROCEDURE dbo.KB_SP_UserRole_List
    @UserId BIGINT
AS
/*  Purpose : List a user's platform role names. */
BEGIN
    SET NOCOUNT ON;
    SELECT r.Name, r.NormalizedName
      FROM dbo.KB_UserPlatformRoles AS ur
      JOIN dbo.KB_PlatformRoles AS r ON r.RoleId = ur.RoleId
     WHERE ur.UserId = @UserId;
END
