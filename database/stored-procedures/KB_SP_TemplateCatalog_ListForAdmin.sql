CREATE OR ALTER PROCEDURE dbo.KB_SP_TemplateCatalog_ListForAdmin
AS
/*  Purpose : The industry catalogue for the administrators (spec §32): business categories, industries with their
              default template, and every template version with its status and the number of businesses using it.
    Tenancy : Platform (administrators only).
    Result  : 1 categories; 2 industries; 3 template versions.
*/
BEGIN
    SET NOCOUNT ON;
    SELECT c.BusinessCategoryId, c.Code, c.SortOrder, c.IsActive,
           (SELECT COUNT(*) FROM dbo.KB_Industries AS i WHERE i.BusinessCategoryId = c.BusinessCategoryId) AS Industries
      FROM dbo.KB_BusinessCategories AS c
     ORDER BY c.SortOrder;

    SELECT i.IndustryId, i.Code, c.Code AS CategoryCode, i.SortOrder, i.IsActive, t.Code AS TemplateCode, t.CurrentPublishedVersionId,
           (SELECT COUNT(*) FROM dbo.KB_Tenants AS x WHERE x.IndustryId = i.IndustryId) AS Businesses
      FROM dbo.KB_Industries AS i
      JOIN dbo.KB_BusinessCategories AS c ON c.BusinessCategoryId = i.BusinessCategoryId
      LEFT JOIN dbo.KB_DiaryTemplates AS t ON t.TemplateId = i.DefaultTemplateId
     ORDER BY c.SortOrder, i.SortOrder;

    SELECT v.TemplateVersionId, t.Code AS TemplateCode, v.VersionNumber, v.SchemaVersion, v.StatusCode, v.CreatedUtc, v.PublishedUtc, v.RetiredUtc,
           CAST(CASE WHEN t.CurrentPublishedVersionId = v.TemplateVersionId THEN 1 ELSE 0 END AS BIT) AS IsCurrent,
           (SELECT COUNT(*) FROM dbo.KB_Tenants AS x WHERE x.TemplateVersionId = v.TemplateVersionId) AS Businesses
      FROM dbo.KB_DiaryTemplateVersions AS v
      JOIN dbo.KB_DiaryTemplates AS t ON t.TemplateId = v.TemplateId
     ORDER BY t.Code, v.VersionNumber DESC;
END
