CREATE OR ALTER PROCEDURE dbo.KB_SP_UserClaim_List
    @UserId BIGINT
AS
/*  Purpose : List a user's claims. */
BEGIN
    SET NOCOUNT ON;
    SELECT UserClaimId, ClaimType, ClaimValue FROM dbo.KB_UserClaims WHERE UserId = @UserId ORDER BY UserClaimId;
END
