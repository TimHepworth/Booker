CREATE OR ALTER PROCEDURE dbo.KB_SP_UserToken_Remove
    @UserId         BIGINT,
    @LoginProvider  NVARCHAR (128),
    @Name           NVARCHAR (128)
AS
/*  Purpose : Remove an authentication token. */
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DELETE dbo.KB_UserTokens WHERE UserId = @UserId AND LoginProvider = @LoginProvider AND Name = @Name;
END
