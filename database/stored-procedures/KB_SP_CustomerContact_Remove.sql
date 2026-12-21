CREATE OR ALTER PROCEDURE dbo.KB_SP_CustomerContact_Remove
    @TenantId           INT,
    @ActorUserId        BIGINT,
    @CustomerContactId  BIGINT
AS
/*  Purpose : Remove an extra contact.
    Tenancy : Tenant-scoped. Needs Customers.Manage.
    Errors  : 50403, 50404.
*/
BEGIN
    SET NOCOUNT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Customers.Manage'))
        THROW 50403, N'Not allowed.', 1;

    DELETE dbo.KB_CustomerContacts WHERE TenantId = @TenantId AND CustomerContactId = @CustomerContactId;
    IF @@ROWCOUNT = 0
        THROW 50404, N'Contact not found.', 1;
END
