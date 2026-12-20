CREATE OR ALTER PROCEDURE dbo.KB_SP_TemplateVersion_Find
    @Code           VARCHAR (100),
    @VersionNumber  INT = NULL
AS
/*  Purpose : Find a template version by stable code and version number; with no version number, the
              template's current published version.
    Tenancy : Platform (read-only reference data).
    Result  : Zero or one row: TemplateVersionId, VersionNumber, StatusCode, SourceHash.
*/
BEGIN
    SET NOCOUNT ON;

    SELECT v.TemplateVersionId, v.VersionNumber, v.StatusCode, v.SourceHash
      FROM dbo.KB_DiaryTemplates AS t
      JOIN dbo.KB_DiaryTemplateVersions AS v
        ON v.TemplateId = t.TemplateId
       AND ((@VersionNumber IS NULL AND v.TemplateVersionId = t.CurrentPublishedVersionId)
            OR v.VersionNumber = @VersionNumber)
     WHERE t.Code = @Code;
END
