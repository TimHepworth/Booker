CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsMessage_MarkSettled
    @TenantId        INT,
    @SmsMessageId    BIGINT,
    @SegmentsBilled  INT
AS
/*  Purpose : The provider's billed segment count has been applied to the wallet (KB_SP_SmsWallet_SettleUsage).
    Tenancy : Tenant-scoped.
*/
BEGIN
    SET NOCOUNT ON;
    UPDATE dbo.KB_SmsMessages SET SegmentsBilled = @SegmentsBilled, CreditsSettled = 1, UpdatedUtc = SYSUTCDATETIME()
     WHERE TenantId = @TenantId AND SmsMessageId = @SmsMessageId;
END
