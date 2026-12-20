CREATE OR ALTER PROCEDURE dbo.KB_SP_UserPreference_Get
    @UserId BIGINT
AS
/*  Purpose : Get a user's language, theme and last business. Result: zero or one row. */
BEGIN
    SET NOCOUNT ON;
    SELECT UserId, PreferredCulture, PreferredTheme, LastTenantId FROM dbo.KB_UserPreferences WHERE UserId = @UserId;
END
