CREATE OR ALTER PROCEDURE dbo.KB_SP_TenantConfiguration_Get
    @TenantId  INT
AS
/*  Purpose : The business's pinned template version and its own configuration layers, for the resolver.
    Tenancy : Tenant-scoped. @TenantId comes from the server-side tenant context only.
    Result  : 1 zero or one row: IndustryId, IndustryCode, TemplateVersionId;
              2 overrides (path, value); 3 business terminology; 4 industry terminology.
*/
BEGIN
    SET NOCOUNT ON;

    SELECT t.IndustryId, i.Code AS IndustryCode, t.TemplateVersionId
      FROM dbo.KB_Tenants AS t
      LEFT JOIN dbo.KB_Industries AS i ON i.IndustryId = t.IndustryId
     WHERE t.TenantId = @TenantId;

    SELECT OverridePath, ValueJson FROM dbo.KB_TenantTemplateOverrides WHERE TenantId = @TenantId;

    SELECT Culture, TermKey, Singular, Plural FROM dbo.KB_TenantTerminology WHERE TenantId = @TenantId;

    SELECT it.Culture, it.TermKey, it.Singular, it.Plural
      FROM dbo.KB_Tenants AS t
      JOIN dbo.KB_IndustryTerminology AS it ON it.ScopeCode = 'Industry' AND it.ScopeId = t.IndustryId
     WHERE t.TenantId = @TenantId;
END
