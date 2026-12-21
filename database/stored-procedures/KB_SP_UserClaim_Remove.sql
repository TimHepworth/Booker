CREATE OR ALTER PROCEDURE dbo.KB_SP_UserClaim_Remove
    @UserId      BIGINT,
    @ClaimType   NVARCHAR (256),
    @ClaimValue  NVARCHAR (1024)
AS
/*  Purpose : Remove matching claims from a user. */
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DELETE dbo.KB_UserClaims
     WHERE UserId = @UserId AND ClaimType = @ClaimType
       AND (ClaimValue = @ClaimValue OR (ClaimValue IS NULL AND @ClaimValue IS NULL));
END
