CREATE TABLE dbo.KB_SchemaVersions
(
    SchemaVersionId   INT             IDENTITY (1, 1) NOT NULL,
    ScriptName        NVARCHAR (200)  NOT NULL,
    ScriptKind        VARCHAR (20)    NOT NULL,
    FirstAppliedUtc   DATETIME2 (0)   NOT NULL CONSTRAINT DF_KB_SchemaVersions_FirstAppliedUtc DEFAULT SYSUTCDATETIME(),
    LastAppliedUtc    DATETIME2 (0)   NOT NULL CONSTRAINT DF_KB_SchemaVersions_LastAppliedUtc DEFAULT SYSUTCDATETIME(),
    AppliedCount      INT             NOT NULL CONSTRAINT DF_KB_SchemaVersions_AppliedCount DEFAULT 1,
    CONSTRAINT PK_KB_SchemaVersions PRIMARY KEY CLUSTERED (SchemaVersionId),
    CONSTRAINT UQ_KB_SchemaVersions_ScriptName UNIQUE (ScriptName),
    -- Migration: runs once (data motion). Seed: idempotent, re-applied on every deploy.
    CONSTRAINT CK_KB_SchemaVersions_ScriptKind CHECK (ScriptKind IN ('Migration', 'Seed'))
);
