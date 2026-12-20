CREATE TABLE dbo.KB_UserLogins
(
    LoginProvider        NVARCHAR (128) NOT NULL,
    ProviderKey          NVARCHAR (256) NOT NULL,
    ProviderDisplayName  NVARCHAR (256) NULL,
    UserId               BIGINT         NOT NULL,
    CONSTRAINT PK_KB_UserLogins PRIMARY KEY CLUSTERED (LoginProvider, ProviderKey),
    CONSTRAINT FK_KB_UserLogins_KB_Users FOREIGN KEY (UserId) REFERENCES dbo.KB_Users (UserId) ON DELETE CASCADE
);
