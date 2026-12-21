CREATE OR ALTER PROCEDURE dbo.KB_SP_NotificationQueue_GetSmsContext
    @TenantId             INT,
    @NotificationQueueId  BIGINT
AS
/*  Purpose : Everything the dispatcher needs to re-check an SMS notification immediately before sending (spec §27)
              and to write it: the appointment as it is now, the customer's number, consent and language, the
              business's settings and the wording in that language. Never internal notes or service names.
    Tenancy : Tenant-scoped.
    Result  : One row (none if not found).
*/
BEGIN
    SET NOCOUNT ON;
    SELECT q.NotificationQueueId, q.Kind, q.AppointmentId, q.CustomerId, q.SmsReminderRuleId, q.AppointmentStartUtc, q.StaleAfterUtc, q.Attempts,
           t.DisplayName AS BusinessName, t.DefaultCulture AS TenantCulture,
           a.StartUtc AS CurrentStartUtc, a.TimeZoneId, a.StatusCode AS AppointmentStatus,
           c.GivenName, c.DisplayName AS CustomerName, c.Phone, c.PreferredCulture, c.SmsReminders, c.IsArchived,
           CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.KB_AppointmentAttendees AS x WHERE x.TenantId = q.TenantId AND x.AppointmentId = q.AppointmentId
                                     AND x.CustomerId = q.CustomerId AND x.CancelledUtc IS NULL) THEN 1 ELSE 0 END AS BIT) AS IsAttending,
           (SELECT TOP (1) st.DisplayName FROM dbo.KB_AppointmentStaff AS s JOIN dbo.KB_Staff AS st ON st.TenantId = s.TenantId AND st.StaffId = s.StaffId
             WHERE s.TenantId = q.TenantId AND s.AppointmentId = q.AppointmentId AND s.IsActive = 1 ORDER BY s.SequenceNo) AS StaffName,
           ss.SenderId,
           CAST(CASE q.Kind WHEN 'Reminder' THEN ss.RemindersEnabled WHEN 'Confirmation' THEN ss.ConfirmationsEnabled
                            WHEN 'Cancellation' THEN ss.CancellationsEnabled WHEN 'Reschedule' THEN ss.ReschedulesEnabled ELSE 0 END AS BIT) AS KindEnabled,
           CAST(CASE WHEN q.SmsReminderRuleId IS NULL OR EXISTS (SELECT 1 FROM dbo.KB_SmsReminderRules AS r WHERE r.TenantId = q.TenantId
                                     AND r.SmsReminderRuleId = q.SmsReminderRuleId AND r.IsActive = 1) THEN 1 ELSE 0 END AS BIT) AS RuleActive,
           l.Culture, ISNULL(ot.Body, dt.Body) AS TemplateBody,
           m.SmsMessageId, m.StatusCode AS MessageStatus, m.CreditReference
      FROM dbo.KB_NotificationQueue AS q
      JOIN dbo.KB_Tenants AS t ON t.TenantId = q.TenantId
      JOIN dbo.KB_SmsSettings AS ss ON ss.TenantId = q.TenantId
      LEFT JOIN dbo.KB_Appointments AS a ON a.TenantId = q.TenantId AND a.AppointmentId = q.AppointmentId
      LEFT JOIN dbo.KB_Customers AS c ON c.TenantId = q.TenantId AND c.CustomerId = q.CustomerId
      CROSS APPLY (SELECT CASE WHEN ISNULL(c.PreferredCulture, t.DefaultCulture) LIKE 'fr%' THEN 'fr-FR' ELSE 'en-GB' END AS Culture) AS l
      LEFT JOIN dbo.KB_NotificationTemplates AS dt ON dt.TenantId IS NULL AND dt.Kind = q.Kind AND dt.Channel = 'Sms' AND dt.Culture = l.Culture
      LEFT JOIN dbo.KB_NotificationTemplates AS ot ON ot.TenantId = q.TenantId AND ot.Kind = q.Kind AND ot.Channel = 'Sms' AND ot.Culture = l.Culture
      LEFT JOIN dbo.KB_SmsMessages AS m ON m.TenantId = q.TenantId AND m.NotificationQueueId = q.NotificationQueueId
     WHERE q.TenantId = @TenantId AND q.NotificationQueueId = @NotificationQueueId AND q.Channel = 'Sms';
END
