CREATE OR ALTER PROCEDURE dbo.KB_SP_Role_GetById
    @RoleId INT
AS
/*  Purpose : Find a platform role. */
BEGIN
    SET NOCOUNT ON;
    SELECT RoleId, Name, NormalizedName, ConcurrencyStamp FROM dbo.KB_PlatformRoles WHERE RoleId = @RoleId;
END
