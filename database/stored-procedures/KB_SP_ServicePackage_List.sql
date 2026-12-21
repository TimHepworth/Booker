CREATE OR ALTER PROCEDURE dbo.KB_SP_ServicePackage_List
    @TenantId  INT
AS
/*  Purpose : The business's session packages, active first.
    Tenancy : Tenant-scoped.
    Result  : Packages with the service name.
*/
BEGIN
    SET NOCOUNT ON;

    SELECT p.ServicePackageId, p.Name, p.ServiceId, s.Name AS ServiceName, p.SessionCount, p.PriceAmount, p.CurrencyCode, p.ValidityDays,
           p.IsActive, p.RowVersion
      FROM dbo.KB_ServicePackages AS p
      JOIN dbo.KB_Services AS s ON s.TenantId = p.TenantId AND s.ServiceId = p.ServiceId
     WHERE p.TenantId = @TenantId
     ORDER BY p.IsActive DESC, p.Name, p.ServicePackageId;
END
