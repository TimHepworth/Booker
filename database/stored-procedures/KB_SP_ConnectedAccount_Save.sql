CREATE OR ALTER PROCEDURE dbo.KB_SP_ConnectedAccount_Save
    @TenantId         INT,
    @StripeAccountId  VARCHAR (100),
    @ActorUserId      BIGINT = NULL
AS
/*  Purpose : Records the business's new Stripe Connect account. If one was recorded meanwhile, that one stands.
    Tenancy : Tenant-scoped.
    Result  : StripeAccountId (the one that stands).
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRAN;
    IF NOT EXISTS (SELECT 1 FROM dbo.KB_ConnectedStripeAccounts WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = @TenantId)
    BEGIN
        INSERT dbo.KB_ConnectedStripeAccounts (TenantId, StripeAccountId) VALUES (@TenantId, @StripeAccountId);
        INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
        VALUES (@TenantId, @ActorUserId, CASE WHEN @ActorUserId IS NULL THEN 'System' ELSE 'User' END, 'Payments.AccountCreated', 'Tenant',
                CAST(@TenantId AS VARCHAR (64)));
    END
    COMMIT;
    SELECT StripeAccountId FROM dbo.KB_ConnectedStripeAccounts WHERE TenantId = @TenantId;
END
