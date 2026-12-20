CREATE OR ALTER PROCEDURE dbo.KB_SP_User_Update
    @UserId                    BIGINT,
    @ExpectedConcurrencyStamp  NVARCHAR (256),
    @UserName                  NVARCHAR (256),
    @NormalizedUserName        NVARCHAR (256),
    @Email                     NVARCHAR (256),
    @NormalizedEmail           NVARCHAR (256),
    @EmailConfirmed            BIT,
    @PasswordHash              NVARCHAR (512),
    @SecurityStamp             NVARCHAR (256),
    @NewConcurrencyStamp       NVARCHAR (256),
    @PhoneNumber               NVARCHAR (50),
    @PhoneNumberConfirmed      BIT,
    @TwoFactorEnabled          BIT,
    @LockoutEndUtc             DATETIMEOFFSET (0),
    @LockoutEnabled            BIT,
    @AccessFailedCount         INT,
    @DisplayName               NVARCHAR (200)
AS
/*  Purpose : Update an Identity user with optimistic concurrency on ConcurrencyStamp.
    Errors  : 50404 user not found; 50409 concurrency stamp mismatch.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE dbo.KB_Users
       SET UserName = @UserName, NormalizedUserName = @NormalizedUserName, Email = @Email,
           NormalizedEmail = @NormalizedEmail, EmailConfirmed = @EmailConfirmed, PasswordHash = @PasswordHash,
           SecurityStamp = @SecurityStamp, ConcurrencyStamp = @NewConcurrencyStamp, PhoneNumber = @PhoneNumber,
           PhoneNumberConfirmed = @PhoneNumberConfirmed, TwoFactorEnabled = @TwoFactorEnabled,
           LockoutEndUtc = @LockoutEndUtc, LockoutEnabled = @LockoutEnabled,
           AccessFailedCount = @AccessFailedCount, DisplayName = @DisplayName, ModifiedUtc = SYSUTCDATETIME()
     WHERE UserId = @UserId AND ConcurrencyStamp = @ExpectedConcurrencyStamp;

    IF @@ROWCOUNT = 0
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM dbo.KB_Users WHERE UserId = @UserId)
            THROW 50404, N'User not found.', 1;
        THROW 50409, N'User was modified by another operation.', 1;
    END
END
