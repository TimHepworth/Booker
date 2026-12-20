CREATE TABLE dbo.KB_PlatformRoles
(
    RoleId            INT             IDENTITY (1, 1) NOT NULL,
    Name              NVARCHAR (256)  NOT NULL,
    NormalizedName    NVARCHAR (256)  NOT NULL,
    ConcurrencyStamp  NVARCHAR (256)  NOT NULL,
    CONSTRAINT PK_KB_PlatformRoles PRIMARY KEY CLUSTERED (RoleId),
    CONSTRAINT UQ_KB_PlatformRoles_NormalizedName UNIQUE (NormalizedName)
);
