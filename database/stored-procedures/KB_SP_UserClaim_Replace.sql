CREATE OR ALTER PROCEDURE dbo.KB_SP_UserClaim_Replace
    @UserId         BIGINT,
    @ClaimType      NVARCHAR (256),
    @ClaimValue     NVARCHAR (1024),
    @NewClaimType   NVARCHAR (256),
    @NewClaimValue  NVARCHAR (1024)
AS
/*  Purpose : Replace matching claims on a user. */
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    UPDATE dbo.KB_UserClaims
       SET ClaimType = @NewClaimType, ClaimValue = @NewClaimValue
     WHERE UserId = @UserId AND ClaimType = @ClaimType
       AND (ClaimValue = @ClaimValue OR (ClaimValue IS NULL AND @ClaimValue IS NULL));
END
