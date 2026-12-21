CREATE OR ALTER PROCEDURE dbo.KB_SP_RoleClaim_Remove
    @RoleId      INT,
    @ClaimType   NVARCHAR (256),
    @ClaimValue  NVARCHAR (1024)
AS
/*  Purpose : Remove matching claims from a platform role. */
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DELETE dbo.KB_PlatformRoleClaims
     WHERE RoleId = @RoleId AND ClaimType = @ClaimType
       AND (ClaimValue = @ClaimValue OR (ClaimValue IS NULL AND @ClaimValue IS NULL));
END
