CREATE TABLE dbo.KB_AuditLogs
(
    AuditLogId    BIGINT          IDENTITY (1, 1) NOT NULL,
    TenantId      INT             NULL,
    ActorUserId   BIGINT          NULL,
    ActorKind     VARCHAR (20)    NOT NULL,
    Action        VARCHAR (100)   NOT NULL,
    EntityType    VARCHAR (100)   NOT NULL,
    EntityId      VARCHAR (64)    NULL,
    DetailsJson   NVARCHAR (MAX)  NULL,
    CreatedUtc    DATETIME2 (0)   NOT NULL CONSTRAINT DF_KB_AuditLogs_CreatedUtc DEFAULT SYSUTCDATETIME(),
    CONSTRAINT PK_KB_AuditLogs PRIMARY KEY CLUSTERED (AuditLogId),
    CONSTRAINT CK_KB_AuditLogs_ActorKind CHECK (ActorKind IN ('User', 'System', 'Public', 'Webhook')),
    CONSTRAINT CK_KB_AuditLogs_DetailsJson CHECK (DetailsJson IS NULL OR ISJSON(DetailsJson) = 1)
);
