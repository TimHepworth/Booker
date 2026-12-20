CREATE TABLE dbo.KB_Permissions
(
    PermissionId  SMALLINT      NOT NULL,
    Code          VARCHAR (64)  NOT NULL,
    Area          VARCHAR (64)  NOT NULL,
    CONSTRAINT PK_KB_Permissions PRIMARY KEY CLUSTERED (PermissionId),
    CONSTRAINT UQ_KB_Permissions_Code UNIQUE (Code)
);
