/*
0002: Foundation schema (Phase 1): identity, tenancy, roles and permissions, preferences,
data protection keys, audit log; table type KB_TT_IdList; role kb_app_executor.
*/

-- KB_Users
CREATE TABLE dbo.KB_Users
(
    UserId                BIGINT            IDENTITY (1, 1) NOT NULL,
    PublicId              UNIQUEIDENTIFIER  NOT NULL CONSTRAINT DF_KB_Users_PublicId DEFAULT NEWSEQUENTIALID(),
    UserName              NVARCHAR (256)    NOT NULL,
    NormalizedUserName    NVARCHAR (256)    NOT NULL,
    Email                 NVARCHAR (256)    NULL,
    NormalizedEmail       NVARCHAR (256)    NULL,
    EmailConfirmed        BIT               NOT NULL CONSTRAINT DF_KB_Users_EmailConfirmed DEFAULT 0,
    PasswordHash          NVARCHAR (512)    NULL,
    SecurityStamp         NVARCHAR (256)    NULL,
    ConcurrencyStamp      NVARCHAR (256)    NOT NULL,
    PhoneNumber           NVARCHAR (50)     NULL,
    PhoneNumberConfirmed  BIT               NOT NULL CONSTRAINT DF_KB_Users_PhoneNumberConfirmed DEFAULT 0,
    TwoFactorEnabled      BIT               NOT NULL CONSTRAINT DF_KB_Users_TwoFactorEnabled DEFAULT 0,
    LockoutEndUtc         DATETIMEOFFSET (0) NULL,
    LockoutEnabled        BIT               NOT NULL CONSTRAINT DF_KB_Users_LockoutEnabled DEFAULT 1,
    AccessFailedCount     INT               NOT NULL CONSTRAINT DF_KB_Users_AccessFailedCount DEFAULT 0,
    DisplayName           NVARCHAR (200)    NOT NULL,
    CreatedUtc            DATETIME2 (0)     NOT NULL CONSTRAINT DF_KB_Users_CreatedUtc DEFAULT SYSUTCDATETIME(),
    ModifiedUtc           DATETIME2 (0)     NULL,
    CONSTRAINT PK_KB_Users PRIMARY KEY CLUSTERED (UserId),
    CONSTRAINT UQ_KB_Users_PublicId UNIQUE (PublicId),
    CONSTRAINT UQ_KB_Users_NormalizedUserName UNIQUE (NormalizedUserName),
    CONSTRAINT CK_KB_Users_AccessFailedCount CHECK (AccessFailedCount >= 0)
);

GO

-- KB_UserClaims
CREATE TABLE dbo.KB_UserClaims
(
    UserClaimId  BIGINT          IDENTITY (1, 1) NOT NULL,
    UserId       BIGINT          NOT NULL,
    ClaimType    NVARCHAR (256)  NOT NULL,
    ClaimValue   NVARCHAR (1024) NULL,
    CONSTRAINT PK_KB_UserClaims PRIMARY KEY CLUSTERED (UserClaimId),
    CONSTRAINT FK_KB_UserClaims_KB_Users FOREIGN KEY (UserId) REFERENCES dbo.KB_Users (UserId) ON DELETE CASCADE
);

GO

-- KB_UserLogins
CREATE TABLE dbo.KB_UserLogins
(
    LoginProvider        NVARCHAR (128) NOT NULL,
    ProviderKey          NVARCHAR (256) NOT NULL,
    ProviderDisplayName  NVARCHAR (256) NULL,
    UserId               BIGINT         NOT NULL,
    CONSTRAINT PK_KB_UserLogins PRIMARY KEY CLUSTERED (LoginProvider, ProviderKey),
    CONSTRAINT FK_KB_UserLogins_KB_Users FOREIGN KEY (UserId) REFERENCES dbo.KB_Users (UserId) ON DELETE CASCADE
);

GO

-- KB_UserTokens
CREATE TABLE dbo.KB_UserTokens
(
    UserId         BIGINT          NOT NULL,
    LoginProvider  NVARCHAR (128)  NOT NULL,
    Name           NVARCHAR (128)  NOT NULL,
    Value          NVARCHAR (MAX)  NULL,
    CONSTRAINT PK_KB_UserTokens PRIMARY KEY CLUSTERED (UserId, LoginProvider, Name),
    CONSTRAINT FK_KB_UserTokens_KB_Users FOREIGN KEY (UserId) REFERENCES dbo.KB_Users (UserId) ON DELETE CASCADE
);

GO

-- KB_PlatformRoles
CREATE TABLE dbo.KB_PlatformRoles
(
    RoleId            INT             IDENTITY (1, 1) NOT NULL,
    Name              NVARCHAR (256)  NOT NULL,
    NormalizedName    NVARCHAR (256)  NOT NULL,
    ConcurrencyStamp  NVARCHAR (256)  NOT NULL,
    CONSTRAINT PK_KB_PlatformRoles PRIMARY KEY CLUSTERED (RoleId),
    CONSTRAINT UQ_KB_PlatformRoles_NormalizedName UNIQUE (NormalizedName)
);

GO

-- KB_UserPlatformRoles
CREATE TABLE dbo.KB_UserPlatformRoles
(
    UserId  BIGINT NOT NULL,
    RoleId  INT    NOT NULL,
    CONSTRAINT PK_KB_UserPlatformRoles PRIMARY KEY CLUSTERED (UserId, RoleId),
    CONSTRAINT FK_KB_UserPlatformRoles_KB_Users FOREIGN KEY (UserId) REFERENCES dbo.KB_Users (UserId) ON DELETE CASCADE,
    CONSTRAINT FK_KB_UserPlatformRoles_KB_PlatformRoles FOREIGN KEY (RoleId) REFERENCES dbo.KB_PlatformRoles (RoleId) ON DELETE CASCADE
);

GO

-- KB_PlatformRoleClaims
CREATE TABLE dbo.KB_PlatformRoleClaims
(
    RoleClaimId  INT             IDENTITY (1, 1) NOT NULL,
    RoleId       INT             NOT NULL,
    ClaimType    NVARCHAR (256)  NOT NULL,
    ClaimValue   NVARCHAR (1024) NULL,
    CONSTRAINT PK_KB_PlatformRoleClaims PRIMARY KEY CLUSTERED (RoleClaimId),
    CONSTRAINT FK_KB_PlatformRoleClaims_KB_PlatformRoles FOREIGN KEY (RoleId) REFERENCES dbo.KB_PlatformRoles (RoleId) ON DELETE CASCADE
);

GO

-- KB_Tenants
CREATE TABLE dbo.KB_Tenants
(
    TenantId          INT               IDENTITY (1, 1) NOT NULL,
    PublicId          UNIQUEIDENTIFIER  NOT NULL CONSTRAINT DF_KB_Tenants_PublicId DEFAULT NEWSEQUENTIALID(),
    Slug              VARCHAR (80)      NOT NULL,
    DisplayName       NVARCHAR (200)    NOT NULL,
    TimeZoneId        VARCHAR (64)      NOT NULL,
    DefaultCulture    VARCHAR (10)      NOT NULL,
    CurrencyCode      CHAR (3)          NOT NULL,
    StatusCode        VARCHAR (20)      NOT NULL CONSTRAINT DF_KB_Tenants_StatusCode DEFAULT 'Active',
    OnboardingStep    TINYINT           NOT NULL CONSTRAINT DF_KB_Tenants_OnboardingStep DEFAULT 1,
    CreatedUtc        DATETIME2 (0)     NOT NULL CONSTRAINT DF_KB_Tenants_CreatedUtc DEFAULT SYSUTCDATETIME(),
    CreatedByUserId   BIGINT            NOT NULL,
    ModifiedUtc       DATETIME2 (0)     NULL,
    ModifiedByUserId  BIGINT            NULL,
    RowVersion        ROWVERSION        NOT NULL,
    CONSTRAINT PK_KB_Tenants PRIMARY KEY CLUSTERED (TenantId),
    CONSTRAINT UQ_KB_Tenants_PublicId UNIQUE (PublicId),
    CONSTRAINT UQ_KB_Tenants_Slug UNIQUE (Slug),
    CONSTRAINT FK_KB_Tenants_KB_Users_CreatedBy FOREIGN KEY (CreatedByUserId) REFERENCES dbo.KB_Users (UserId),
    CONSTRAINT CK_KB_Tenants_Slug CHECK (Slug NOT LIKE '%[^a-z0-9-]%' AND LEN(Slug) >= 3),
    CONSTRAINT CK_KB_Tenants_CurrencyCode CHECK (CurrencyCode IN ('GBP', 'EUR')),
    CONSTRAINT CK_KB_Tenants_StatusCode CHECK (StatusCode IN ('Active', 'Suspended', 'Closed'))
);

GO

-- KB_Roles
CREATE TABLE dbo.KB_Roles
(
    RoleId     SMALLINT      NOT NULL,
    Code       VARCHAR (64)  NOT NULL,
    SortOrder  SMALLINT      NOT NULL,
    CONSTRAINT PK_KB_Roles PRIMARY KEY CLUSTERED (RoleId),
    CONSTRAINT UQ_KB_Roles_Code UNIQUE (Code)
);

GO

-- KB_Permissions
CREATE TABLE dbo.KB_Permissions
(
    PermissionId  SMALLINT      NOT NULL,
    Code          VARCHAR (64)  NOT NULL,
    Area          VARCHAR (64)  NOT NULL,
    CONSTRAINT PK_KB_Permissions PRIMARY KEY CLUSTERED (PermissionId),
    CONSTRAINT UQ_KB_Permissions_Code UNIQUE (Code)
);

GO

-- KB_RolePermissions
-- Platform default role permissions. Tenant-specific customisation (Advanced permissions)
-- arrives in a later phase as a separate tenant-owned table.
CREATE TABLE dbo.KB_RolePermissions
(
    RoleId        SMALLINT NOT NULL,
    PermissionId  SMALLINT NOT NULL,
    CONSTRAINT PK_KB_RolePermissions PRIMARY KEY CLUSTERED (RoleId, PermissionId),
    CONSTRAINT FK_KB_RolePermissions_KB_Roles FOREIGN KEY (RoleId) REFERENCES dbo.KB_Roles (RoleId),
    CONSTRAINT FK_KB_RolePermissions_KB_Permissions FOREIGN KEY (PermissionId) REFERENCES dbo.KB_Permissions (PermissionId)
);

GO

-- KB_TenantUsers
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

GO

-- KB_UserPreferences
CREATE TABLE dbo.KB_UserPreferences
(
    UserId            BIGINT         NOT NULL,
    PreferredCulture  VARCHAR (10)   NULL,
    PreferredTheme    VARCHAR (10)   NOT NULL CONSTRAINT DF_KB_UserPreferences_PreferredTheme DEFAULT 'System',
    LastTenantId      INT            NULL,
    ModifiedUtc       DATETIME2 (0)  NOT NULL CONSTRAINT DF_KB_UserPreferences_ModifiedUtc DEFAULT SYSUTCDATETIME(),
    CONSTRAINT PK_KB_UserPreferences PRIMARY KEY CLUSTERED (UserId),
    CONSTRAINT FK_KB_UserPreferences_KB_Users FOREIGN KEY (UserId) REFERENCES dbo.KB_Users (UserId) ON DELETE CASCADE,
    CONSTRAINT FK_KB_UserPreferences_KB_Tenants FOREIGN KEY (LastTenantId) REFERENCES dbo.KB_Tenants (TenantId),
    CONSTRAINT CK_KB_UserPreferences_PreferredTheme CHECK (PreferredTheme IN ('Light', 'Dark', 'System'))
);

GO

-- KB_DataProtectionKeys
CREATE TABLE dbo.KB_DataProtectionKeys
(
    DataProtectionKeyId  INT             IDENTITY (1, 1) NOT NULL,
    FriendlyName         NVARCHAR (256)  NOT NULL,
    XmlData              NVARCHAR (MAX)  NOT NULL,
    CreatedUtc           DATETIME2 (0)   NOT NULL CONSTRAINT DF_KB_DataProtectionKeys_CreatedUtc DEFAULT SYSUTCDATETIME(),
    CONSTRAINT PK_KB_DataProtectionKeys PRIMARY KEY CLUSTERED (DataProtectionKeyId)
);

GO

-- KB_AuditLogs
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

GO

-- Indexes
CREATE INDEX IX_KB_AuditLogs_TenantId_CreatedUtc ON dbo.KB_AuditLogs (TenantId, CreatedUtc);

CREATE INDEX IX_KB_PlatformRoleClaims_RoleId ON dbo.KB_PlatformRoleClaims (RoleId);

CREATE INDEX IX_KB_TenantUsers_UserId ON dbo.KB_TenantUsers (UserId) INCLUDE (TenantId, RoleId, StatusCode);

CREATE INDEX IX_KB_UserClaims_ClaimType_ClaimValue ON dbo.KB_UserClaims (ClaimType) INCLUDE (ClaimValue, UserId);

CREATE INDEX IX_KB_UserClaims_UserId ON dbo.KB_UserClaims (UserId);

CREATE INDEX IX_KB_UserLogins_UserId ON dbo.KB_UserLogins (UserId);

CREATE INDEX IX_KB_UserPlatformRoles_RoleId ON dbo.KB_UserPlatformRoles (RoleId);

CREATE UNIQUE INDEX IX_KB_Users_NormalizedEmail ON dbo.KB_Users (NormalizedEmail) WHERE NormalizedEmail IS NOT NULL;

GO

CREATE TYPE dbo.KB_TT_IdList AS TABLE
(
    Id BIGINT NOT NULL PRIMARY KEY
);

GO

-- Application runtime role. Members may only EXECUTE KB_SP_ procedures and use KB_TT_ types
-- (granted by security/Grants.sql). No table permissions are ever granted.
CREATE ROLE kb_app_executor AUTHORIZATION dbo;
GO
