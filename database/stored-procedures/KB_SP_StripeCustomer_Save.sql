CREATE OR ALTER PROCEDURE dbo.KB_SP_StripeCustomer_Save
    @TenantId          INT,
    @StripeCustomerId  VARCHAR (100)
AS
/*  Purpose : Records the business's Stripe customer. If one was recorded meanwhile, that one stands (the caller
              uses the id returned, so two simultaneous checkouts never make two customers stick).
    Tenancy : Tenant-scoped.
    Result  : StripeCustomerId (the one that stands).
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRAN;
    IF NOT EXISTS (SELECT 1 FROM dbo.KB_StripeCustomers WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = @TenantId)
        INSERT dbo.KB_StripeCustomers (TenantId, StripeCustomerId) VALUES (@TenantId, @StripeCustomerId);
    COMMIT;
    SELECT StripeCustomerId FROM dbo.KB_StripeCustomers WHERE TenantId = @TenantId;
END
