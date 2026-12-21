CREATE OR ALTER PROCEDURE dbo.KB_SP_CustomerNote_Add
    @TenantId         INT,
    @ActorUserId      BIGINT,
    @CustomerId       BIGINT,
    @Body             NVARCHAR (4000),
    @IsConfidential   BIT,
    @CustomerNoteId   BIGINT OUTPUT
AS
/*  Purpose : Add a note to a customer. Notes are not edited, so the history stays truthful.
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

    INSERT dbo.KB_CustomerNotes (TenantId, CustomerId, Body, IsConfidential, CreatedByUserId)
    VALUES (@TenantId, @CustomerId, @Body, @IsConfidential, @ActorUserId);
    SET @CustomerNoteId = SCOPE_IDENTITY();
END
