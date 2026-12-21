CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsWallet_ListTransactions
    @TenantId  INT,
    @Top       INT = 50,
    @BeforeId  BIGINT = NULL
AS
/*  Purpose : The business's SMS credit history, newest first, a page at a time.
    Tenancy : Tenant-scoped.
    Result  : SmsCreditTransactionId, Kind, AvailableDelta, ReservedDelta, AvailableAfter, ReservedAfter, Reference, Note,
              CreatedUtc.
*/
BEGIN
    SET NOCOUNT ON;
    SELECT TOP (CASE WHEN @Top BETWEEN 1 AND 200 THEN @Top ELSE 50 END)
           SmsCreditTransactionId, Kind, AvailableDelta, ReservedDelta, AvailableAfter, ReservedAfter, Reference, Note, CreatedUtc
      FROM dbo.KB_SmsCreditTransactions
     WHERE TenantId = @TenantId AND (@BeforeId IS NULL OR SmsCreditTransactionId < @BeforeId)
     ORDER BY SmsCreditTransactionId DESC;
END
