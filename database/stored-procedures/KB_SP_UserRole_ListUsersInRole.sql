CREATE OR ALTER PROCEDURE dbo.KB_SP_UserRole_ListUsersInRole
    @NormalizedName NVARCHAR (256)
AS
/*  Purpose : List users in a platform role. Result: user rows. */
BEGIN
    SET NOCOUNT ON;
    SELECT u.UserId, u.PublicId, u.UserName, u.NormalizedUserName, u.Email, u.NormalizedEmail, u.EmailConfirmed,
           u.PasswordHash, u.SecurityStamp, u.ConcurrencyStamp, u.PhoneNumber, u.PhoneNumberConfirmed,
           u.TwoFactorEnabled, u.LockoutEndUtc, u.LockoutEnabled, u.AccessFailedCount, u.DisplayName, u.CreatedUtc
      FROM dbo.KB_UserPlatformRoles AS ur
      JOIN dbo.KB_PlatformRoles AS r ON r.RoleId = ur.RoleId
      JOIN dbo.KB_Users AS u ON u.UserId = ur.UserId
     WHERE r.NormalizedName = @NormalizedName;
END
