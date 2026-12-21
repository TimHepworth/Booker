CREATE OR ALTER PROCEDURE dbo.KB_SP_AuditLog_List
    @TenantId      INT = NULL,
    @ActionPrefix  VARCHAR (100) = NULL,
    @BeforeId      BIGINT = NULL,
    @Take          INT = 100
AS
/*  Purpose : The audit history (spec §32 operational logs), newest first, paged by id. Optionally one business, or
              actions starting with a prefix (for example "Subscription" or "Webhook").
    Tenancy : Platform (administrators only).
*/
BEGIN
    SET NOCOUNT ON;
    SELECT TOP (@Take) l.AuditLogId, l.TenantId, t.DisplayName AS BusinessName, l.ActorUserId, u.Email AS ActorEmail, l.ActorKind,
           l.Action, l.EntityType, l.EntityId, l.DetailsJson, l.CreatedUtc
      FROM dbo.KB_AuditLogs AS l
      LEFT JOIN dbo.KB_Tenants AS t ON t.TenantId = l.TenantId
      LEFT JOIN dbo.KB_Users AS u ON u.UserId = l.ActorUserId
     WHERE (@TenantId IS NULL OR l.TenantId = @TenantId)
       AND (@ActionPrefix IS NULL OR l.Action LIKE REPLACE(REPLACE(@ActionPrefix, '[', '[[]'), '%', '[%]') + '%')
       AND (@BeforeId IS NULL OR l.AuditLogId < @BeforeId)
     ORDER BY l.AuditLogId DESC;
END
