CREATE TABLE dbo.KB_TenantUsers
(
    TenantId          INT            NOT NULL,
    TenantUserId      BIGINT         IDENTITY (1, 1) NOT NULL,
    UserId            BIGINT         NOT NULL,
    RoleId            SMALLINT       NOT NULL,
    StatusCode        VARCHAR (20)   NOT NULL CONSTRAINT DF_KB_TenantUsers_StatusCode DEFAULT 'Active',
    JoinedUtc         DATETIME2 (0)  NOT NULL CONSTRAINT DF_KB_TenantUsers_JoinedUtc DEFAULT SYSUTCDATETIME(),
    CreatedByUserId   BIGINT         NOT NULL,
    ModifiedUtc       DATETIME2 (0)  NULL,
    ModifiedByUserId  BIGINT         NULL,
    RowVersion        ROWVERSION     NOT NULL,
    CONSTRAINT PK_KB_TenantUsers PRIMARY KEY CLUSTERED (TenantUserId),
    CONSTRAINT UQ_KB_TenantUsers_TenantId_TenantUserId UNIQUE (TenantId, TenantUserId),
    CONSTRAINT UQ_KB_TenantUsers_TenantId_UserId UNIQUE (TenantId, UserId),
    CONSTRAINT FK_KB_TenantUsers_KB_Tenants FOREIGN KEY (TenantId) REFERENCES dbo.KB_Tenants (TenantId),
    CONSTRAINT FK_KB_TenantUsers_KB_Users FOREIGN KEY (UserId) REFERENCES dbo.KB_Users (UserId),
    CONSTRAINT FK_KB_TenantUsers_KB_Roles FOREIGN KEY (RoleId) REFERENCES dbo.KB_Roles (RoleId),
    CONSTRAINT CK_KB_TenantUsers_StatusCode CHECK (StatusCode IN ('Active', 'Suspended', 'Removed'))
);
