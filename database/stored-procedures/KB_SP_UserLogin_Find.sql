CREATE OR ALTER PROCEDURE dbo.KB_SP_UserLogin_Find
    @LoginProvider  NVARCHAR (128),
    @ProviderKey    NVARCHAR (256)
AS
/*  Purpose : Find the user id linked to an external login. Result: zero or one row. */
BEGIN
    SET NOCOUNT ON;
    SELECT UserId FROM dbo.KB_UserLogins WHERE LoginProvider = @LoginProvider AND ProviderKey = @ProviderKey;
END
