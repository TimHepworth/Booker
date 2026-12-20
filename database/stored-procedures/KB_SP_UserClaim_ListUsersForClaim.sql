CREATE OR ALTER PROCEDURE dbo.KB_SP_UserClaim_ListUsersForClaim
    @ClaimType   NVARCHAR (256),
    @ClaimValue  NVARCHAR (1024)
AS
/*  Purpose : List users holding a claim. Result: user rows. */
BEGIN
    SET NOCOUNT ON;
    SELECT DISTINCT u.UserId, u.PublicId, u.UserName, u.NormalizedUserName, u.Email, u.NormalizedEmail, u.EmailConfirmed,
           u.PasswordHash, u.SecurityStamp, u.ConcurrencyStamp, u.PhoneNumber, u.PhoneNumberConfirmed,
           u.TwoFactorEnabled, u.LockoutEndUtc, u.LockoutEnabled, u.AccessFailedCount, u.DisplayName, u.CreatedUtc
      FROM dbo.KB_UserClaims AS c
      JOIN dbo.KB_Users AS u ON u.UserId = c.UserId
     WHERE c.ClaimType = @ClaimType
       AND (c.ClaimValue = @ClaimValue OR (c.ClaimValue IS NULL AND @ClaimValue IS NULL));
END
