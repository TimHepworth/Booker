CREATE TABLE dbo.KB_UserTokens
(
    UserId         BIGINT          NOT NULL,
    LoginProvider  NVARCHAR (128)  NOT NULL,
    Name           NVARCHAR (128)  NOT NULL,
    Value          NVARCHAR (MAX)  NULL,
    CONSTRAINT PK_KB_UserTokens PRIMARY KEY CLUSTERED (UserId, LoginProvider, Name),
    CONSTRAINT FK_KB_UserTokens_KB_Users FOREIGN KEY (UserId) REFERENCES dbo.KB_Users (UserId) ON DELETE CASCADE
);
