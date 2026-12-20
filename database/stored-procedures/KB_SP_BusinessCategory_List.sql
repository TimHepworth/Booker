CREATE OR ALTER PROCEDURE dbo.KB_SP_BusinessCategory_List
AS
/*  Purpose : Active business categories. Names come from KB_SP_PlatformTranslation_List.
    Tenancy : Platform (read-only reference data).
*/
BEGIN
    SET NOCOUNT ON;

    SELECT BusinessCategoryId, Code, SortOrder FROM dbo.KB_BusinessCategories WHERE IsActive = 1 ORDER BY SortOrder;
END
