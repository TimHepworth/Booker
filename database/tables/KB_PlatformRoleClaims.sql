CREATE TABLE dbo.KB_PlatformRoleClaims
(
    RoleClaimId  INT             IDENTITY (1, 1) NOT NULL,
    RoleId       INT             NOT NULL,
    ClaimType    NVARCHAR (256)  NOT NULL,
    ClaimValue   NVARCHAR (1024) NULL,
    CONSTRAINT PK_KB_PlatformRoleClaims PRIMARY KEY CLUSTERED (RoleClaimId),
    CONSTRAINT FK_KB_PlatformRoleClaims_KB_PlatformRoles FOREIGN KEY (RoleId) REFERENCES dbo.KB_PlatformRoles (RoleId) ON DELETE CASCADE
);
