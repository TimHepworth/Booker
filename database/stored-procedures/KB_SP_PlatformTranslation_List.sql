CREATE OR ALTER PROCEDURE dbo.KB_SP_PlatformTranslation_List
AS
/*  Purpose : Platform texts (category and industry names) in every culture. Small; cached by the application.
    Tenancy : Platform (read-only reference data).
*/
BEGIN
    SET NOCOUNT ON;

    SELECT Culture, TextKey, TextValue FROM dbo.KB_Translations WHERE ScopeCode = 'Platform' AND ScopeId = 0;
END
