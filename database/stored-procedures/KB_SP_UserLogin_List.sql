CREATE OR ALTER PROCEDURE dbo.KB_SP_UserLogin_List
    @UserId BIGINT
AS
/*  Purpose : List a user's external logins. */
BEGIN
    SET NOCOUNT ON;
    SELECT LoginProvider, ProviderKey, ProviderDisplayName FROM dbo.KB_UserLogins WHERE UserId = @UserId;
END
