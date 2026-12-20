CREATE OR ALTER PROCEDURE dbo.KB_SP_Industry_List
AS
/*  Purpose : Active industries with their category and default template. An industry can be chosen by a
              business when its template has a current published version (CurrentPublishedVersionId not null).
    Tenancy : Platform (read-only reference data).
*/
BEGIN
    SET NOCOUNT ON;

    SELECT i.IndustryId, i.Code, c.Code AS CategoryCode, i.SortOrder, t.Code AS TemplateCode, t.CurrentPublishedVersionId
      FROM dbo.KB_Industries AS i
      JOIN dbo.KB_BusinessCategories AS c ON c.BusinessCategoryId = i.BusinessCategoryId
      LEFT JOIN dbo.KB_DiaryTemplates AS t ON t.TemplateId = i.DefaultTemplateId
     WHERE i.IsActive = 1 AND c.IsActive = 1
     ORDER BY c.SortOrder, i.SortOrder;
END
