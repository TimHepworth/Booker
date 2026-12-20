CREATE OR ALTER PROCEDURE dbo.KB_SP_UserLogin_Remove
    @UserId         BIGINT,
    @LoginProvider  NVARCHAR (128),
    @ProviderKey    NVARCHAR (256)
AS
/*  Purpose : Unlink an external login from a user. */
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DELETE dbo.KB_UserLogins WHERE UserId = @UserId AND LoginProvider = @LoginProvider AND ProviderKey = @ProviderKey;
END
