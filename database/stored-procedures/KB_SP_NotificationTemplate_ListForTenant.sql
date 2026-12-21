CREATE OR ALTER PROCEDURE dbo.KB_SP_NotificationTemplate_ListForTenant
    @TenantId  INT
AS
/*  Purpose : The SMS wording the business sends, per kind and culture: its own where it has one, else the platform
              default (which is also returned, for "reset").
    Tenancy : Tenant-scoped.
    Result  : Kind, Culture, Body, DefaultBody, IsCustom.
*/
BEGIN
    SET NOCOUNT ON;
    SELECT d.Kind, d.Culture, ISNULL(t.Body, d.Body) AS Body, d.Body AS DefaultBody,
           CAST(CASE WHEN t.NotificationTemplateId IS NULL THEN 0 ELSE 1 END AS BIT) AS IsCustom
      FROM dbo.KB_NotificationTemplates AS d
      LEFT JOIN dbo.KB_NotificationTemplates AS t
        ON t.TenantId = @TenantId AND t.Kind = d.Kind AND t.Channel = d.Channel AND t.Culture = d.Culture
     WHERE d.TenantId IS NULL AND d.Channel = 'Sms'
     ORDER BY CASE d.Kind WHEN 'Confirmation' THEN 1 WHEN 'Reminder' THEN 2 WHEN 'Reschedule' THEN 3 ELSE 4 END, d.Culture;
END
