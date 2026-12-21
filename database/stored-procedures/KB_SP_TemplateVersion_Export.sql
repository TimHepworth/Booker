CREATE OR ALTER PROCEDURE dbo.KB_SP_TemplateVersion_Export
    @TemplateVersionId  INT
AS
/*  Purpose : The template version's original JSON, for export and for validating business overrides.
    Tenancy : Platform (read-only reference data).
    Result  : Zero or one row: SourceJson, SourceHash.
*/
BEGIN
    SET NOCOUNT ON;

    SELECT SourceJson, SourceHash FROM dbo.KB_DiaryTemplateVersions WHERE TemplateVersionId = @TemplateVersionId;
END
