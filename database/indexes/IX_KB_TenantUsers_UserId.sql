CREATE INDEX IX_KB_TenantUsers_UserId ON dbo.KB_TenantUsers (UserId) INCLUDE (TenantId, RoleId, StatusCode);
