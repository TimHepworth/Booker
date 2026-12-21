CREATE OR ALTER PROCEDURE dbo.KB_SP_UserPreference_Set
    @UserId            BIGINT,
    @PreferredCulture  VARCHAR (10),
    @PreferredTheme    VARCHAR (10),
    @LastTenantId      INT
AS
/*  Purpose : Save user preferences. NULL parameters leave the stored value unchanged.
    Errors  : 50403 when @LastTenantId is not one of the user's active businesses.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @LastTenantId IS NOT NULL AND NOT EXISTS
        (SELECT 1 FROM dbo.KB_TenantUsers WHERE TenantId = @LastTenantId AND UserId = @UserId AND StatusCode = 'Active')
        THROW 50403, N'Not a member of this business.', 1;

    BEGIN TRAN;
        UPDATE dbo.KB_UserPreferences WITH (UPDLOCK, HOLDLOCK)
           SET PreferredCulture = ISNULL(@PreferredCulture, PreferredCulture),
               PreferredTheme   = ISNULL(@PreferredTheme, PreferredTheme),
               LastTenantId     = ISNULL(@LastTenantId, LastTenantId),
               ModifiedUtc      = SYSUTCDATETIME()
         WHERE UserId = @UserId;

        IF @@ROWCOUNT = 0
            INSERT dbo.KB_UserPreferences (UserId, PreferredCulture, PreferredTheme, LastTenantId)
            VALUES (@UserId, @PreferredCulture, ISNULL(@PreferredTheme, 'System'), @LastTenantId);
    COMMIT;
END
