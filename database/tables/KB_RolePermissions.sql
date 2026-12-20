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
