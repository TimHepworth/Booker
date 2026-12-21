CREATE OR ALTER PROCEDURE dbo.KB_SP_NotificationQueue_Complete
    @TenantId             INT,
    @NotificationQueueId  BIGINT,
    @StatusCode           VARCHAR (30),
    @Reason               VARCHAR (50) = NULL,
    @Error                NVARCHAR (400) = NULL
AS
/*  Purpose : Records how a notification ended: Sent, Skipped (no longer valid, with the reason), Failed, or
              FailedInsufficientCredits. A message not sent for lack of credits is never discarded silently: the
              business is emailed (at most once a day) and the row stays visible; it is not sent later (spec §28).
    Tenancy : Tenant-scoped.
    Errors  : 50400 Notification.StatusInvalid.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @StatusCode NOT IN ('Sent', 'Skipped', 'Failed', 'FailedInsufficientCredits', 'Cancelled')
        THROW 50400, N'Notification.StatusInvalid', 1;

    DECLARE @Now DATETIME2 (0) = SYSUTCDATETIME();
    BEGIN TRAN;
    UPDATE dbo.KB_NotificationQueue
       SET StatusCode = @StatusCode, Reason = @Reason, LastError = LEFT(@Error, 400), LeaseUntilUtc = NULL, CompletedUtc = @Now
     WHERE TenantId = @TenantId AND NotificationQueueId = @NotificationQueueId;

    IF @@ROWCOUNT > 0 AND @StatusCode = 'FailedInsufficientCredits'
    BEGIN
        DECLARE @Key VARCHAR (200) = CONCAT('email:nocredit:', @TenantId, ':', CONVERT (CHAR (8), @Now, 112));
        IF NOT EXISTS (SELECT 1 FROM dbo.KB_NotificationQueue WHERE IdempotencyKey = @Key)
            INSERT dbo.KB_NotificationQueue (TenantId, Kind, Channel, ScheduledForUtc, IdempotencyKey) VALUES (@TenantId, 'SmsNotSent', 'Email', @Now, @Key);
    END
    COMMIT;
END
