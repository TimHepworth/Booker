CREATE OR ALTER PROCEDURE dbo.KB_SP_Role_GetByNormalizedName
    @NormalizedName NVARCHAR (256)
AS
/*  Purpose : Find a platform role by normalised name. */
BEGIN
    SET NOCOUNT ON;
    SELECT RoleId, Name, NormalizedName, ConcurrencyStamp FROM dbo.KB_PlatformRoles WHERE NormalizedName = @NormalizedName;
END
