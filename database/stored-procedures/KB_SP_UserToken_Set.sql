CREATE OR ALTER PROCEDURE dbo.KB_SP_UserToken_Set
    @UserId         BIGINT,
    @LoginProvider  NVARCHAR (128),
    @Name           NVARCHAR (128),
    @Value          NVARCHAR (MAX)
AS
/*  Purpose : Insert or update an authentication token. */
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRAN;
        UPDATE dbo.KB_UserTokens WITH (UPDLOCK, HOLDLOCK)
           SET Value = @Value
         WHERE UserId = @UserId AND LoginProvider = @LoginProvider AND Name = @Name;
        IF @@ROWCOUNT = 0
            INSERT dbo.KB_UserTokens (UserId, LoginProvider, Name, Value) VALUES (@UserId, @LoginProvider, @Name, @Value);
    COMMIT;
END
