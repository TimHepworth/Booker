CREATE OR ALTER PROCEDURE dbo.KB_SP_NotificationQueue_ListForTenant
    @TenantId  INT,
    @Top       INT = 50
AS
/*  Purpose : The business's recent SMS notifications, newest first, with the message's delivery status and credits:
              what was sent, what is scheduled, what was skipped or failed and why.
    Tenancy : Tenant-scoped.
    Result  : NotificationQueueId, Kind, StatusCode, Reason, ScheduledForUtc, CompletedUtc, AppointmentStartUtc,
              CustomerName, MessageStatus, SegmentsEstimated, SegmentsBilled, ErrorCode.
*/
BEGIN
    SET NOCOUNT ON;
    SELECT TOP (CASE WHEN @Top BETWEEN 1 AND 200 THEN @Top ELSE 50 END)
           q.NotificationQueueId, q.Kind, q.StatusCode, q.Reason, q.ScheduledForUtc, q.CompletedUtc, q.AppointmentStartUtc,
           c.DisplayName AS CustomerName, m.StatusCode AS MessageStatus, m.SegmentsEstimated, m.SegmentsBilled, m.ErrorCode
      FROM dbo.KB_NotificationQueue AS q
      LEFT JOIN dbo.KB_Customers AS c ON c.TenantId = q.TenantId AND c.CustomerId = q.CustomerId
      LEFT JOIN dbo.KB_SmsMessages AS m ON m.TenantId = q.TenantId AND m.NotificationQueueId = q.NotificationQueueId
     WHERE q.TenantId = @TenantId AND q.Channel = 'Sms'
     ORDER BY q.NotificationQueueId DESC;
END
