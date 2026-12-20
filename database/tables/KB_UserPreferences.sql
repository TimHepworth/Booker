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
