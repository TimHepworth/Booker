CREATE OR ALTER PROCEDURE dbo.KB_SP_ConnectedAccount_Get
    @TenantId  INT
AS
/*  Purpose : The business's Stripe Connect account and what it can do, as last fetched from Stripe.
    Tenancy : Tenant-scoped.
    Result  : StripeAccountId, ChargesEnabled, PayoutsEnabled, DetailsSubmitted, CardPaymentsStatus, DefaultCurrency,
              Country, UpdatedFromStripeUtc (no row when none).
*/
BEGIN
    SET NOCOUNT ON;
    SELECT StripeAccountId, ChargesEnabled, PayoutsEnabled, DetailsSubmitted, CardPaymentsStatus, DefaultCurrency, Country, UpdatedFromStripeUtc
      FROM dbo.KB_ConnectedStripeAccounts WHERE TenantId = @TenantId;
END
