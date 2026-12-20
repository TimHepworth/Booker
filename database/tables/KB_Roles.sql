CREATE TABLE dbo.KB_Roles
(
    RoleId     SMALLINT      NOT NULL,
    Code       VARCHAR (64)  NOT NULL,
    SortOrder  SMALLINT      NOT NULL,
    CONSTRAINT PK_KB_Roles PRIMARY KEY CLUSTERED (RoleId),
    CONSTRAINT UQ_KB_Roles_Code UNIQUE (Code)
);
