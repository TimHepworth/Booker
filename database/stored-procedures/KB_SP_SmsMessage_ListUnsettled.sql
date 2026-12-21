CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsMessage_ListUnsettled
    @OlderThanMinutes  INT = 10,
    @BatchSize         INT = 50,
    @OnlyTenantId      INT = NULL
AS
/*  Purpose : Messages the provider accepted whose billed segments are not yet known (no final callback arrived),
              submitted at least a few minutes ago and within the last three days, for a status check.
              @OnlyTenantId limits the pass to one business (tests, support); NULL means all.
    Tenancy : Platform job; every row keeps its TenantId.
    Result  : TenantId, SmsMessageId, ProviderCode, ProviderMessageId.
*/
BEGIN
    SET NOCOUNT ON;
    SELECT TOP (CASE WHEN @BatchSize BETWEEN 1 AND 500 THEN @BatchSize ELSE 50 END) TenantId, SmsMessageId, ProviderCode, ProviderMessageId
      FROM dbo.KB_SmsMessages
     WHERE CreditsSettled = 0 AND ProviderMessageId IS NOT NULL AND (@OnlyTenantId IS NULL OR TenantId = @OnlyTenantId)
       AND SubmittedUtc <= DATEADD(MINUTE, -ISNULL(@OlderThanMinutes, 10), SYSUTCDATETIME()) AND SubmittedUtc > DATEADD(DAY, -3, SYSUTCDATETIME())
     ORDER BY SubmittedUtc;
END
