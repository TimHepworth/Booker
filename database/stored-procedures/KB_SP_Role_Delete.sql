CREATE OR ALTER PROCEDURE dbo.KB_SP_Role_Delete
    @RoleId                    INT,
    @ExpectedConcurrencyStamp  NVARCHAR (256)
AS
/*  Purpose : Delete a platform role. Errors: 50404, 50409. */
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DELETE dbo.KB_PlatformRoles WHERE RoleId = @RoleId AND ConcurrencyStamp = @ExpectedConcurrencyStamp;
    IF @@ROWCOUNT = 0
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM dbo.KB_PlatformRoles WHERE RoleId = @RoleId)
            THROW 50404, N'Role not found.', 1;
        THROW 50409, N'Role was modified by another operation.', 1;
    END
END
