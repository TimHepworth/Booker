CREATE TABLE dbo.KB_UserPlatformRoles
(
    UserId  BIGINT NOT NULL,
    RoleId  INT    NOT NULL,
    CONSTRAINT PK_KB_UserPlatformRoles PRIMARY KEY CLUSTERED (UserId, RoleId),
    CONSTRAINT FK_KB_UserPlatformRoles_KB_Users FOREIGN KEY (UserId) REFERENCES dbo.KB_Users (UserId) ON DELETE CASCADE,
    CONSTRAINT FK_KB_UserPlatformRoles_KB_PlatformRoles FOREIGN KEY (RoleId) REFERENCES dbo.KB_PlatformRoles (RoleId) ON DELETE CASCADE
);
