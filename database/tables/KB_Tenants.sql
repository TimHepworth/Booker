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
