CREATE OR ALTER PROCEDURE dbo.KB_SP_Role_Create
    @Name              NVARCHAR (256),
    @NormalizedName    NVARCHAR (256),
    @ConcurrencyStamp  NVARCHAR (256),
    @RoleId            INT OUTPUT
AS
/*  Purpose : Create a platform role (Identity). Tenant roles live in KB_Roles. */
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    INSERT dbo.KB_PlatformRoles (Name, NormalizedName, ConcurrencyStamp) VALUES (@Name, @NormalizedName, @ConcurrencyStamp);
    SET @RoleId = CAST(SCOPE_IDENTITY() AS INT);
END
