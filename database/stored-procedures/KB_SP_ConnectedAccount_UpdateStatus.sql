CREATE OR ALTER PROCEDURE dbo.KB_SP_ConnectedAccount_UpdateStatus
    @StripeAccountId     VARCHAR (100),
    @ChargesEnabled      BIT,
    @PayoutsEnabled      BIT,
    @DetailsSubmitted    BIT,
    @CardPaymentsStatus  VARCHAR (20) = NULL,
    @DefaultCurrency     CHAR (3) = NULL,
    @Country             CHAR (2) = NULL
AS
/*  Purpose : Stores what a connected account can do, as just fetched from Stripe (account.updated, or the owner
              returning from onboarding). The business is found by the account id.
    Tenancy : Resolved from the Stripe account id (never from user input).
    Result  : TenantId (no row when the account is not one of ours).
*/
BEGIN
    SET NOCOUNT ON;
    UPDATE dbo.KB_ConnectedStripeAccounts
       SET ChargesEnabled = @ChargesEnabled, PayoutsEnabled = @PayoutsEnabled, DetailsSubmitted = @DetailsSubmitted,
           CardPaymentsStatus = @CardPaymentsStatus, DefaultCurrency = UPPER(@DefaultCurrency), Country = UPPER(@Country),
           UpdatedFromStripeUtc = SYSUTCDATETIME()
    OUTPUT inserted.TenantId
     WHERE StripeAccountId = @StripeAccountId;
END
