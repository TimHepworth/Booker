CREATE OR ALTER PROCEDURE dbo.KB_SP_NotificationQueue_GetEmailContext
    @TenantId             INT,
    @NotificationQueueId  BIGINT
AS
/*  Purpose : An email to the business (low balance, messages not sent, automatic top-up): the wording in the
              business's language, the current balance, and the addresses of its active owners.
    Tenancy : Tenant-scoped.
    Result  : 1) Kind, DataJson, BusinessName, Culture, AvailableCredits, CurrencyCode, Subject, Body (none if not found).
              2) Email (one row per active owner with an address).
*/
BEGIN
    SET NOCOUNT ON;
    SELECT q.Kind, q.DataJson, t.DisplayName AS BusinessName, l.Culture, ISNULL(w.AvailableCredits, 0) AS AvailableCredits, t.CurrencyCode,
           tpl.Subject, tpl.Body
      FROM dbo.KB_NotificationQueue AS q
      JOIN dbo.KB_Tenants AS t ON t.TenantId = q.TenantId
      LEFT JOIN dbo.KB_SmsWallets AS w ON w.TenantId = q.TenantId
      CROSS APPLY (SELECT CASE WHEN t.DefaultCulture LIKE 'fr%' THEN 'fr-FR' ELSE 'en-GB' END AS Culture) AS l
      LEFT JOIN dbo.KB_NotificationTemplates AS tpl ON tpl.TenantId IS NULL AND tpl.Kind = q.Kind AND tpl.Channel = 'Email' AND tpl.Culture = l.Culture
     WHERE q.TenantId = @TenantId AND q.NotificationQueueId = @NotificationQueueId AND q.Channel = 'Email';

    SELECT DISTINCT u.Email
      FROM dbo.KB_TenantUsers AS tu
      JOIN dbo.KB_Roles AS r ON r.RoleId = tu.RoleId AND r.Code = 'BusinessOwner'
      JOIN dbo.KB_Users AS u ON u.UserId = tu.UserId
     WHERE tu.TenantId = @TenantId AND tu.StatusCode = 'Active' AND u.Email IS NOT NULL;
END
