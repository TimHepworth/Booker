CREATE OR ALTER PROCEDURE dbo.KB_SP_CustomerPackage_Sell
    @TenantId           INT,
    @ActorUserId        BIGINT,
    @CustomerId         BIGINT,
    @ServicePackageId   INT,
    @CustomerPackageId  BIGINT OUTPUT
AS
/*  Purpose : Record that a customer bought a package (paid in person; online payment comes with Stripe, Phase 10).
              The sessions, price and expiry are copied from the package as it is now.
    Tenancy : Tenant-scoped. Needs Customers.Manage.
    Errors  : 50400 Packages.Inactive; 50403; 50404.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Customers.Manage'))
        THROW 50403, N'Not allowed.', 1;
    IF NOT EXISTS (SELECT 1 FROM dbo.KB_Customers WHERE TenantId = @TenantId AND CustomerId = @CustomerId AND ArchivedUtc IS NULL)
        THROW 50404, N'Customer not found.', 1;
    IF NOT EXISTS (SELECT 1 FROM dbo.KB_ServicePackages WHERE TenantId = @TenantId AND ServicePackageId = @ServicePackageId)
        THROW 50404, N'Package not found.', 1;
    IF NOT EXISTS (SELECT 1 FROM dbo.KB_ServicePackages WHERE TenantId = @TenantId AND ServicePackageId = @ServicePackageId AND IsActive = 1)
        THROW 50400, N'Packages.Inactive', 1;

    DECLARE @Now DATETIME2 (0) = SYSUTCDATETIME();

    INSERT dbo.KB_CustomerPackages
        (TenantId, CustomerId, ServicePackageId, ServiceId, Name, SessionsTotal, PriceAmount, CurrencyCode, PurchasedUtc, ExpiresUtc, SoldByUserId)
    SELECT @TenantId, @CustomerId, p.ServicePackageId, p.ServiceId, p.Name, p.SessionCount, p.PriceAmount, p.CurrencyCode, @Now,
           CASE WHEN p.ValidityDays IS NULL THEN NULL ELSE DATEADD (DAY, p.ValidityDays, @Now) END, @ActorUserId
      FROM dbo.KB_ServicePackages AS p
     WHERE p.TenantId = @TenantId AND p.ServicePackageId = @ServicePackageId;
    SET @CustomerPackageId = SCOPE_IDENTITY ();

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, 'User', 'CustomerPackage.Sell', 'Customer', CAST(@CustomerId AS VARCHAR (64)));
END
