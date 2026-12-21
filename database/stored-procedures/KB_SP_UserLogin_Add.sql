CREATE OR ALTER PROCEDURE dbo.KB_SP_UserLogin_Add
    @UserId               BIGINT,
    @LoginProvider        NVARCHAR (128),
    @ProviderKey          NVARCHAR (256),
    @ProviderDisplayName  NVARCHAR (256)
AS
/*  Purpose : Link an external login to a user. */
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    INSERT dbo.KB_UserLogins (LoginProvider, ProviderKey, ProviderDisplayName, UserId)
    VALUES (@LoginProvider, @ProviderKey, @ProviderDisplayName, @UserId);
END
