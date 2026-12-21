CREATE OR ALTER PROCEDURE dbo.KB_SP_User_Create
    @UserName              NVARCHAR (256),
    @NormalizedUserName    NVARCHAR (256),
    @Email                 NVARCHAR (256),
    @NormalizedEmail       NVARCHAR (256),
    @EmailConfirmed        BIT,
    @PasswordHash          NVARCHAR (512),
    @SecurityStamp         NVARCHAR (256),
    @ConcurrencyStamp      NVARCHAR (256),
    @PhoneNumber           NVARCHAR (50),
    @PhoneNumberConfirmed  BIT,
    @TwoFactorEnabled      BIT,
    @LockoutEndUtc         DATETIMEOFFSET (0),
    @LockoutEnabled        BIT,
    @AccessFailedCount     INT,
    @DisplayName           NVARCHAR (200),
    @UserId                BIGINT            OUTPUT,
    @PublicId              UNIQUEIDENTIFIER  OUTPUT
AS
/*  Purpose : Create an Identity user (platform-wide, not tenant-scoped).
    Errors  : 2627/2601 duplicate user name or email (translated by the application).
    Result  : Output parameters @UserId, @PublicId.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Ids TABLE (UserId BIGINT, PublicId UNIQUEIDENTIFIER);

    INSERT dbo.KB_Users
        (UserName, NormalizedUserName, Email, NormalizedEmail, EmailConfirmed, PasswordHash, SecurityStamp,
         ConcurrencyStamp, PhoneNumber, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEndUtc, LockoutEnabled,
         AccessFailedCount, DisplayName)
    OUTPUT inserted.UserId, inserted.PublicId INTO @Ids
    VALUES
        (@UserName, @NormalizedUserName, @Email, @NormalizedEmail, @EmailConfirmed, @PasswordHash, @SecurityStamp,
         @ConcurrencyStamp, @PhoneNumber, @PhoneNumberConfirmed, @TwoFactorEnabled, @LockoutEndUtc, @LockoutEnabled,
         @AccessFailedCount, @DisplayName);

    SELECT @UserId = UserId, @PublicId = PublicId FROM @Ids;
END
