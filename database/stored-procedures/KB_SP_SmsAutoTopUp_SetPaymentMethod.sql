CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsAutoTopUp_SetPaymentMethod
    @StripeCustomerId       VARCHAR (100),
    @StripePaymentMethodId  VARCHAR (100)
AS
/*  Purpose : The card saved for off-session automatic top-ups, from a completed setup-mode Checkout (verified by
              webhook). The business is found from its Stripe customer, which Booker created.
    Tenancy : Resolved from the Stripe customer id.
    Result  : TenantId (no row: not a Booker customer).
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @TenantId INT = (SELECT TenantId FROM dbo.KB_StripeCustomers WHERE StripeCustomerId = @StripeCustomerId);
    IF @TenantId IS NULL
        RETURN;
    BEGIN TRAN;
    UPDATE dbo.KB_SmsSettings SET StripePaymentMethodId = @StripePaymentMethodId, ModifiedUtc = SYSUTCDATETIME() WHERE TenantId = @TenantId;
    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, NULL, 'Webhook', 'Sms.AutoTopUpCardSaved', 'SmsSettings', CAST(@TenantId AS VARCHAR (64)));
    COMMIT;
    SELECT @TenantId AS TenantId;
END
