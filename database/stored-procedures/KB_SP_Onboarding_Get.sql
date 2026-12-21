CREATE OR ALTER PROCEDURE dbo.KB_SP_Onboarding_Get
    @TenantId  INT
AS
/*  Purpose : Where the business is in onboarding, with what it has set up so far.
    Tenancy : Tenant-scoped.
    Result  : One row (zero = not found).
*/
BEGIN
    SET NOCOUNT ON;

    SELECT t.OnboardingStep, t.IndustryId, t.TemplateVersionId,
           (SELECT COUNT(*) FROM dbo.KB_Locations WHERE TenantId = t.TenantId AND IsActive = 1) AS LocationCount,
           (SELECT COUNT(*) FROM dbo.KB_Staff WHERE TenantId = t.TenantId AND IsActive = 1) AS StaffCount,
           (SELECT COUNT(*) FROM dbo.KB_Services WHERE TenantId = t.TenantId AND IsActive = 1) AS ServiceCount,
           (SELECT COUNT(*) FROM dbo.KB_Resources WHERE TenantId = t.TenantId AND IsActive = 1) AS ResourceCount
      FROM dbo.KB_Tenants AS t
     WHERE t.TenantId = @TenantId;
END
