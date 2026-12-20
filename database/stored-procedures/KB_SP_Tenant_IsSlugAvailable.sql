CREATE OR ALTER PROCEDURE dbo.KB_SP_Tenant_IsSlugAvailable
    @Slug VARCHAR (80)
AS
/*  Purpose : Check whether a public booking slug is free. Result: scalar BIT. */
BEGIN
    SET NOCOUNT ON;
    SELECT CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.KB_Tenants WHERE Slug = @Slug) THEN 0 ELSE 1 END AS BIT);
END
