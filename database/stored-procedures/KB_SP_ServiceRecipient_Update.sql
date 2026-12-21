CREATE OR ALTER PROCEDURE dbo.KB_SP_ServiceRecipient_Update
    @TenantId            INT,
    @ActorUserId         BIGINT,
    @ServiceRecipientId  BIGINT,
    @ExpectedRowVersion  BINARY (8),
    @DisplayName         NVARCHAR (200),
    @IsArchived          BIT
AS
/*  Purpose : Rename or archive a service recipient.
    Tenancy : Tenant-scoped. Needs Customers.Manage.
    Errors  : 50403, 50404, 50409.
    Result  : One row: RowVersion.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Customers.Manage'))
        THROW 50403, N'Not allowed.', 1;

    UPDATE dbo.KB_ServiceRecipients SET DisplayName = @DisplayName, IsArchived = @IsArchived
     WHERE TenantId = @TenantId AND ServiceRecipientId = @ServiceRecipientId AND RowVersion = @ExpectedRowVersion;

    IF @@ROWCOUNT = 0
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM dbo.KB_ServiceRecipients WHERE TenantId = @TenantId AND ServiceRecipientId = @ServiceRecipientId)
            THROW 50404, N'Recipient not found.', 1;
        THROW 50409, N'Recipient was changed by someone else.', 1;
    END

    SELECT RowVersion FROM dbo.KB_ServiceRecipients WHERE TenantId = @TenantId AND ServiceRecipientId = @ServiceRecipientId;
END
