CREATE OR ALTER PROCEDURE dbo.KB_SP_Tenant_GetPublicProfileBySlug
    @Slug VARCHAR (80)
AS
/*  Purpose : The public face of a business for its booking page (/book/{slug}).
    Tenancy : Resolves the tenant from the slug (ARCHITECTURE §4.1). Only active businesses with a template
              applied are returned, and only what a visitor may see.
    Result  : Zero or one row: TenantId, PublicId, Slug, DisplayName, TimeZoneId, DefaultCulture, CurrencyCode.
*/
BEGIN
    SET NOCOUNT ON;
    SELECT t.TenantId, t.PublicId, t.Slug, t.DisplayName, t.TimeZoneId, t.DefaultCulture, t.CurrencyCode
      FROM dbo.KB_Tenants AS t
     WHERE t.Slug = @Slug
       AND t.StatusCode = 'Active'
       AND t.TemplateVersionId IS NOT NULL;
END
