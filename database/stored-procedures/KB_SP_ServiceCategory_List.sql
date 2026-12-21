CREATE OR ALTER PROCEDURE dbo.KB_SP_ServiceCategory_List
    @TenantId  INT
AS
/*  Purpose : The business's service categories.
    Tenancy : Tenant-scoped.
*/
BEGIN
    SET NOCOUNT ON;

    SELECT ServiceCategoryId, Name, SortOrder FROM dbo.KB_ServiceCategories
     WHERE TenantId = @TenantId ORDER BY SortOrder, Name;
END
