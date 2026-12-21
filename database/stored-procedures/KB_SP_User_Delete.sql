CREATE OR ALTER PROCEDURE dbo.KB_SP_User_Delete
    @UserId                    BIGINT,
    @ExpectedConcurrencyStamp  NVARCHAR (256)
AS
/*  Purpose : Delete an Identity user that has no business memberships or created businesses.
    Errors  : 50404 not found; 50409 concurrency mismatch; 50400 user still owns business data.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF EXISTS (SELECT 1 FROM dbo.KB_TenantUsers WHERE UserId = @UserId)
       OR EXISTS (SELECT 1 FROM dbo.KB_Tenants WHERE CreatedByUserId = @UserId)
        THROW 50400, N'UserHasBusinessData', 1;

    DELETE dbo.KB_Users WHERE UserId = @UserId AND ConcurrencyStamp = @ExpectedConcurrencyStamp;

    IF @@ROWCOUNT = 0
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM dbo.KB_Users WHERE UserId = @UserId)
            THROW 50404, N'User not found.', 1;
        THROW 50409, N'User was modified by another operation.', 1;
    END
END
