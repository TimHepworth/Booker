CREATE OR ALTER PROCEDURE dbo.KB_SP_ServiceRecipient_Create
    @TenantId            INT,
    @ActorUserId         BIGINT,
    @CustomerId          BIGINT,
    @RecipientTypeKey    VARCHAR (50),
    @DisplayName         NVARCHAR (200),
    @ServiceRecipientId  BIGINT OUTPUT
AS
/*  Purpose : Add the pet, vehicle, property, student (or other recipient type of the template) to a customer.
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

    INSERT dbo.KB_ServiceRecipients (TenantId, CustomerId, RecipientTypeKey, DisplayName, CreatedByUserId)
    VALUES (@TenantId, @CustomerId, @RecipientTypeKey, @DisplayName, @ActorUserId);
    SET @ServiceRecipientId = SCOPE_IDENTITY();
END
