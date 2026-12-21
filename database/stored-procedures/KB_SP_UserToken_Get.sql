CREATE OR ALTER PROCEDURE dbo.KB_SP_UserToken_Get
    @UserId         BIGINT,
    @LoginProvider  NVARCHAR (128),
    @Name           NVARCHAR (128)
AS
/*  Purpose : Get an authentication token value. Result: zero or one row. */
BEGIN
    SET NOCOUNT ON;
    SELECT Value FROM dbo.KB_UserTokens WHERE UserId = @UserId AND LoginProvider = @LoginProvider AND Name = @Name;
END
