CREATE OR ALTER PROCEDURE dbo.KB_SP_CustomerNote_Remove
    @TenantId        INT,
    @ActorUserId     BIGINT,
    @CustomerNoteId  BIGINT
AS
/*  Purpose : Delete a note (recorded in the audit log).
    Tenancy : Tenant-scoped. Needs Customers.Manage.
    Errors  : 50403, 50404.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Customers.Manage'))
        THROW 50403, N'Not allowed.', 1;

    BEGIN TRAN;
    DELETE dbo.KB_CustomerNotes WHERE TenantId = @TenantId AND CustomerNoteId = @CustomerNoteId;
    IF @@ROWCOUNT = 0
        THROW 50404, N'Note not found.', 1;
    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, 'User', 'Customer.NoteDeleted', 'CustomerNote', CAST(@CustomerNoteId AS VARCHAR (64)));
    COMMIT;
END
