CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsMessage_Create
    @TenantId             INT,
    @NotificationQueueId  BIGINT,
    @CustomerId           BIGINT = NULL,
    @ToNumber             VARCHAR (20),
    @Body                 NVARCHAR (1000),
    @Encoding             VARCHAR (5),
    @Segments             INT,
    @ProviderCode         VARCHAR (20)
AS
/*  Purpose : Records the message about to be sent for a notification: one per notification (a retry returns the
              same message).
    Tenancy : Tenant-scoped.
    Result  : SmsMessageId, StatusCode, CreditReference, IsNew.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRAN;
    DECLARE @Id BIGINT, @Status VARCHAR (20), @Reference VARCHAR (100);
    SELECT @Id = SmsMessageId, @Status = StatusCode, @Reference = CreditReference
      FROM dbo.KB_SmsMessages WITH (UPDLOCK, HOLDLOCK) WHERE NotificationQueueId = @NotificationQueueId AND TenantId = @TenantId;
    IF @Id IS NOT NULL
    BEGIN
        COMMIT;
        SELECT @Id AS SmsMessageId, @Status AS StatusCode, @Reference AS CreditReference, CAST(0 AS BIT) AS IsNew;
        RETURN;
    END

    INSERT dbo.KB_SmsMessages (TenantId, NotificationQueueId, CustomerId, ToNumber, Body, Encoding, SegmentsEstimated, ProviderCode)
    VALUES (@TenantId, @NotificationQueueId, @CustomerId, @ToNumber, @Body, @Encoding, @Segments, @ProviderCode);
    SET @Id = SCOPE_IDENTITY();
    COMMIT;
    SELECT @Id AS SmsMessageId, 'Pending' AS StatusCode, CAST(NULL AS VARCHAR (100)) AS CreditReference, CAST(1 AS BIT) AS IsNew;
END
