/*
0012: Platform administration and the business dashboard (Phase 13). Administrative changes are written to the
audit log with their own actor kind, so the audit history separates support and configuration work from what a
business does for itself, and the platform-wide audit view and the dashboard's recent activity have indexes.
See docs/ADMINISTRATION.md and DATABASE.md §4.12.
Recovery: a widened CHECK and new indexes only; no data changes.
*/

ALTER TABLE dbo.KB_AuditLogs DROP CONSTRAINT CK_KB_AuditLogs_ActorKind;
GO
ALTER TABLE dbo.KB_AuditLogs ADD CONSTRAINT CK_KB_AuditLogs_ActorKind
    CHECK (ActorKind IN ('User', 'System', 'Public', 'Webhook', 'PlatformAdmin'));
GO

-- The platform audit view pages backwards through every entry (newest first).
CREATE INDEX IX_KB_AuditLogs_CreatedUtc ON dbo.KB_AuditLogs (CreatedUtc DESC, AuditLogId DESC) INCLUDE (TenantId, Action);
GO

-- Recent booking activity on the dashboard reads the newest status changes of one business.
CREATE INDEX IX_KB_AppointmentStatusHistory_Recent ON dbo.KB_AppointmentStatusHistory (TenantId, ChangedUtc DESC)
    INCLUDE (AppointmentId, FromStatusCode, ToStatusCode);
GO

-- Failure review lists in the administration area.
CREATE INDEX IX_KB_NotificationQueue_Failures ON dbo.KB_NotificationQueue (CreatedUtc DESC)
    WHERE StatusCode IN ('Failed', 'FailedInsufficientCredits');
GO
CREATE INDEX IX_KB_StripeWebhookEvents_Failures ON dbo.KB_StripeWebhookEvents (ReceivedUtc DESC)
    WHERE ProcessingStatus IN ('Failed', 'Dead');
GO
