CREATE OR ALTER PROCEDURE dbo.KB_SP_StripeCustomer_Get
    @TenantId  INT
AS
/*  Purpose : The business's Stripe customer id on the platform account (for subscriptions), if it has one, and its
              live Stripe subscription (active, trialing or in its grace period), if any: a business with one changes
              plan through the Stripe Customer Portal rather than a new Checkout.
    Tenancy : Tenant-scoped.
    Result  : One row: StripeCustomerId, LiveSubscriptionId (each NULL when none).
*/
BEGIN
    SET NOCOUNT ON;
    SELECT (SELECT StripeCustomerId FROM dbo.KB_StripeCustomers WHERE TenantId = @TenantId) AS StripeCustomerId,
           (SELECT StripeSubscriptionId FROM dbo.KB_TenantSubscriptions
             WHERE TenantId = @TenantId AND IsCurrent = 1 AND StripeSubscriptionId IS NOT NULL
               AND (StatusCode IN ('Active', 'Trialing', 'PastDue') OR (StatusCode = 'GracePeriod' AND GraceEndsUtc > SYSUTCDATETIME()))) AS LiveSubscriptionId;
END
