/*
Creates the migration journal if it does not exist. Run by the migrator before anything else.
*/
IF OBJECT_ID(N'dbo.KB_SchemaVersions', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.KB_SchemaVersions
    (
        SchemaVersionId   INT             IDENTITY (1, 1) NOT NULL,
        ScriptName        NVARCHAR (260)  NOT NULL,
        ScriptKind        VARCHAR (20)    NOT NULL,
        Checksum          BINARY (32)     NOT NULL,
        FirstAppliedUtc   DATETIME2 (0)   NOT NULL CONSTRAINT DF_KB_SchemaVersions_FirstAppliedUtc DEFAULT SYSUTCDATETIME(),
        LastAppliedUtc    DATETIME2 (0)   NOT NULL CONSTRAINT DF_KB_SchemaVersions_LastAppliedUtc DEFAULT SYSUTCDATETIME(),
        AppliedCount      INT             NOT NULL CONSTRAINT DF_KB_SchemaVersions_AppliedCount DEFAULT 1,
        AppliedBy         NVARCHAR (128)  NOT NULL CONSTRAINT DF_KB_SchemaVersions_AppliedBy DEFAULT SUSER_SNAME(),
        CONSTRAINT PK_KB_SchemaVersions PRIMARY KEY CLUSTERED (SchemaVersionId),
        CONSTRAINT UQ_KB_SchemaVersions_ScriptName UNIQUE (ScriptName),
        -- Migration: runs once. Repeatable: re-run when its content changes. Always: runs on every update.
        CONSTRAINT CK_KB_SchemaVersions_ScriptKind CHECK (ScriptKind IN ('Migration', 'Repeatable', 'Always'))
    );
END
GO
