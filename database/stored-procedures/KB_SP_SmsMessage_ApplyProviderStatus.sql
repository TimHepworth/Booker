CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsMessage_ApplyProviderStatus
    @ProviderCode       VARCHAR (20),
    @ProviderMessageId  VARCHAR (64),
    @StatusCode         VARCHAR (20),
    @ProviderStatus     VARCHAR (20),
    @ErrorCode          VARCHAR (20) = NULL
AS
/*  Purpose : A delivery callback or status check from the provider (spec §27): the event is recorded and the status
              moves forward only (Submitted → Sent → Delivered, or Failed / Undelivered; a late "sent" never undoes
              "delivered").
    Tenancy : Resolved from the provider's message id that Booker stored.
    Result  : TenantId, SmsMessageId, CustomerId, CreditReference, StatusCode, CreditsSettled (no row: not ours).
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @StatusCode NOT IN ('Submitted', 'Sent', 'Delivered', 'Failed', 'Undelivered')
        THROW 50400, N'Sms.StatusInvalid', 1;

    BEGIN TRAN;
    DECLARE @TenantId INT, @Id BIGINT, @Current VARCHAR (20);
    SELECT @TenantId = TenantId, @Id = SmsMessageId, @Current = StatusCode
      FROM dbo.KB_SmsMessages WITH (UPDLOCK, HOLDLOCK) WHERE ProviderCode = @ProviderCode AND ProviderMessageId = @ProviderMessageId;
    IF @Id IS NULL
    BEGIN
        COMMIT;
        RETURN;
    END

    INSERT dbo.KB_SmsDeliveryEvents (TenantId, SmsMessageId, ProviderStatus, ErrorCode) VALUES (@TenantId, @Id, LEFT(@ProviderStatus, 20), @ErrorCode);

    DECLARE @Rank TABLE (StatusCode VARCHAR (20) PRIMARY KEY, Rank INT);
    INSERT @Rank VALUES ('Pending', 0), ('Submitting', 1), ('Submitted', 2), ('Sent', 3), ('Delivered', 4), ('Undelivered', 4), ('Failed', 4);
    IF (SELECT Rank FROM @Rank WHERE StatusCode = @StatusCode) > (SELECT Rank FROM @Rank WHERE StatusCode = @Current)
        UPDATE dbo.KB_SmsMessages SET StatusCode = @StatusCode, ErrorCode = ISNULL(@ErrorCode, ErrorCode), UpdatedUtc = SYSUTCDATETIME()
         WHERE TenantId = @TenantId AND SmsMessageId = @Id;
    COMMIT;

    SELECT TenantId, SmsMessageId, CustomerId, CreditReference, StatusCode, CreditsSettled
      FROM dbo.KB_SmsMessages WHERE TenantId = @TenantId AND SmsMessageId = @Id;
END
