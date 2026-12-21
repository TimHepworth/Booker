CREATE OR ALTER PROCEDURE dbo.KB_SP_UserClaim_Add
    @UserId      BIGINT,
    @ClaimType   NVARCHAR (256),
    @ClaimValue  NVARCHAR (1024)
AS
/*  Purpose : Add a claim to a user. */
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    INSERT dbo.KB_UserClaims (UserId, ClaimType, ClaimValue) VALUES (@UserId, @ClaimType, @ClaimValue);
END
