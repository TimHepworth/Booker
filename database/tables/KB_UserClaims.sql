CREATE TABLE dbo.KB_UserClaims
(
    UserClaimId  BIGINT          IDENTITY (1, 1) NOT NULL,
    UserId       BIGINT          NOT NULL,
    ClaimType    NVARCHAR (256)  NOT NULL,
    ClaimValue   NVARCHAR (1024) NULL,
    CONSTRAINT PK_KB_UserClaims PRIMARY KEY CLUSTERED (UserClaimId),
    CONSTRAINT FK_KB_UserClaims_KB_Users FOREIGN KEY (UserId) REFERENCES dbo.KB_Users (UserId) ON DELETE CASCADE
);
