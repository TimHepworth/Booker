CREATE OR ALTER PROCEDURE dbo.KB_SP_CustomerPackage_ListForCustomer
    @TenantId    INT,
    @CustomerId  BIGINT
AS
/*  Purpose : The packages a customer has bought, newest first, with their balance.
    Tenancy : Tenant-scoped.
    Result  : Customer packages.
*/
BEGIN
    SET NOCOUNT ON;

    SELECT CustomerPackageId, CustomerId, ServicePackageId, ServiceId, Name, SessionsTotal, SessionsUsed, PriceAmount, CurrencyCode,
           PurchasedUtc, ExpiresUtc, CancelledUtc
      FROM dbo.KB_CustomerPackages
     WHERE TenantId = @TenantId AND CustomerId = @CustomerId
     ORDER BY PurchasedUtc DESC, CustomerPackageId DESC;
END
