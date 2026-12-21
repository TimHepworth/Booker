CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsMessage_SetStatus
    @TenantId           INT,
    @SmsMessageId       BIGINT,
    @StatusCode         VARCHAR (20),
    @CreditReference    VARCHAR (100) = NULL,
    @ProviderMessageId  VARCHAR (64) = NULL,
    @ErrorCode          VARCHAR (20) = NULL
AS
/*  Purpose : The dispatcher's steps for one message: Submitting (credits held under CreditReference, about to call
              the provider), Submitted (the provider accepted it, with its id), Pending (to be tried again), or Failed.
    Tenancy : Tenant-scoped.
    Errors  : 50400 Sms.StatusInvalid.
*/
BEGIN
    SET NOCOUNT ON;
    IF @StatusCode NOT IN ('Pending', 'Submitting', 'Submitted', 'Failed')
        THROW 50400, N'Sms.StatusInvalid', 1;
    UPDATE dbo.KB_SmsMessages
       SET StatusCode = @StatusCode,
           CreditReference = CASE WHEN @StatusCode = 'Pending' THEN NULL ELSE ISNULL(@CreditReference, CreditReference) END,
           ProviderMessageId = ISNULL(@ProviderMessageId, ProviderMessageId),
           ErrorCode = @ErrorCode,
           SubmittedUtc = CASE WHEN @StatusCode = 'Submitted' THEN SYSUTCDATETIME() ELSE SubmittedUtc END,
           UpdatedUtc = SYSUTCDATETIME()
     WHERE TenantId = @TenantId AND SmsMessageId = @SmsMessageId;
END
