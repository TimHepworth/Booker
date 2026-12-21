CREATE OR ALTER PROCEDURE dbo.KB_SP_NotificationQueue_ListFailures
    @Take  INT = 100
AS
/*  Purpose : Notifications that could not be sent (spec §32: review notification failures), newest first, with the
              business and the provider's error for SMS. Message bodies and phone numbers are not shown.
    Tenancy : Platform (administrators only).
*/
BEGIN
    SET NOCOUNT ON;
    SELECT TOP (@Take) q.NotificationQueueId, q.TenantId, t.DisplayName AS BusinessName, q.Kind, q.Channel, q.StatusCode, q.Reason,
           q.Attempts, q.LastError, q.CreatedUtc, q.CompletedUtc, m.StatusCode AS SmsStatus, m.ErrorCode AS SmsErrorCode
      FROM dbo.KB_NotificationQueue AS q
      JOIN dbo.KB_Tenants AS t ON t.TenantId = q.TenantId
      LEFT JOIN dbo.KB_SmsMessages AS m ON m.NotificationQueueId = q.NotificationQueueId
     WHERE q.StatusCode IN ('Failed', 'FailedInsufficientCredits') OR m.StatusCode IN ('Failed', 'Undelivered')
     ORDER BY q.CreatedUtc DESC, q.NotificationQueueId DESC;
END
