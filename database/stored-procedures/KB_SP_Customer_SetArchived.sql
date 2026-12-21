CREATE OR ALTER PROCEDURE dbo.KB_SP_Customer_SetArchived
    @TenantId     INT,
    @ActorUserId  BIGINT,
    @CustomerId   BIGINT,
    @IsArchived   BIT
AS
/*  Purpose : Archive a customer (hidden from lists and search, history kept) or restore them.
    Tenancy : Tenant-scoped. Needs Customers.Manage.
    Errors  : 50403, 50404.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Customers.Manage'))
        THROW 50403, N'Not allowed.', 1;

    BEGIN TRAN;

    UPDATE dbo.KB_Customers
       SET IsArchived = @IsArchived, ArchivedUtc = CASE WHEN @IsArchived = 1 THEN SYSUTCDATETIME() END,
           ModifiedUtc = SYSUTCDATETIME(), ModifiedByUserId = @ActorUserId
     WHERE TenantId = @TenantId AND CustomerId = @CustomerId;
    IF @@ROWCOUNT = 0
        THROW 50404, N'Customer not found.', 1;

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, 'User', CASE WHEN @IsArchived = 1 THEN 'Customer.Archived' ELSE 'Customer.Restored' END,
            'Customer', CAST(@CustomerId AS VARCHAR (64)));

    COMMIT;
END
