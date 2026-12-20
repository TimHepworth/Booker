CREATE OR ALTER PROCEDURE dbo.KB_SP_RoleClaim_Add
    @RoleId      INT,
    @ClaimType   NVARCHAR (256),
    @ClaimValue  NVARCHAR (1024)
AS
/*  Purpose : Add a claim to a platform role. */
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    INSERT dbo.KB_PlatformRoleClaims (RoleId, ClaimType, ClaimValue) VALUES (@RoleId, @ClaimType, @ClaimValue);
END
