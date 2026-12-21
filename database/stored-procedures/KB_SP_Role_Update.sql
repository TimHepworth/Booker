CREATE OR ALTER PROCEDURE dbo.KB_SP_Role_Update
    @RoleId                    INT,
    @ExpectedConcurrencyStamp  NVARCHAR (256),
    @Name                      NVARCHAR (256),
    @NormalizedName            NVARCHAR (256),
    @NewConcurrencyStamp       NVARCHAR (256)
AS
/*  Purpose : Update a platform role. Errors: 50404, 50409. */
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    UPDATE dbo.KB_PlatformRoles
       SET Name = @Name, NormalizedName = @NormalizedName, ConcurrencyStamp = @NewConcurrencyStamp
     WHERE RoleId = @RoleId AND ConcurrencyStamp = @ExpectedConcurrencyStamp;
    IF @@ROWCOUNT = 0
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM dbo.KB_PlatformRoles WHERE RoleId = @RoleId)
            THROW 50404, N'Role not found.', 1;
        THROW 50409, N'Role was modified by another operation.', 1;
    END
END
