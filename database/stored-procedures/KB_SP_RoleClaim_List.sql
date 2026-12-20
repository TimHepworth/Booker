CREATE OR ALTER PROCEDURE dbo.KB_SP_RoleClaim_List
    @RoleId INT
AS
/*  Purpose : List a platform role's claims. */
BEGIN
    SET NOCOUNT ON;
    SELECT RoleClaimId, ClaimType, ClaimValue FROM dbo.KB_PlatformRoleClaims WHERE RoleId = @RoleId ORDER BY RoleClaimId;
END
