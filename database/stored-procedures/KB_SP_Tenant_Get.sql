CREATE OR ALTER PROCEDURE dbo.KB_SP_Tenant_Get
    @TenantId INT
AS
/*  Purpose : Get the current tenant's profile.
    Tenancy : Tenant-scoped. @TenantId comes from the server-side tenant context only.
    Result  : Zero or one tenant row.
*/
BEGIN
    SET NOCOUNT ON;
    SELECT t.TenantId, t.PublicId, t.Slug, t.DisplayName, t.TimeZoneId, t.DefaultCulture, t.CurrencyCode, t.StatusCode, t.OnboardingStep, t.CreatedUtc, t.RowVersion
      FROM dbo.KB_Tenants AS t
     WHERE t.TenantId = @TenantId;
END
