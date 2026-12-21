CREATE OR ALTER PROCEDURE dbo.KB_SP_CustomerContact_Add
    @TenantId           INT,
    @ActorUserId        BIGINT,
    @CustomerId         BIGINT,
    @Kind               VARCHAR (10),
    @Label              NVARCHAR (100) = NULL,
    @Value              NVARCHAR (256),
    @CustomerContactId  BIGINT OUTPUT
AS
/*  Purpose : Add an extra email address or phone number to a customer.
    Tenancy : Tenant-scoped. Needs Customers.Manage.
    Errors  : 50403, 50404.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Customers.Manage'))
        THROW 50403, N'Not allowed.', 1;
    IF NOT EXISTS (SELECT 1 FROM dbo.KB_Customers WHERE TenantId = @TenantId AND CustomerId = @CustomerId)
        THROW 50404, N'Customer not found.', 1;

    INSERT dbo.KB_CustomerContacts (TenantId, CustomerId, Kind, Label, Value)
    VALUES (@TenantId, @CustomerId, @Kind, @Label, @Value);
    SET @CustomerContactId = SCOPE_IDENTITY();
END
