-- Reference data: platform roles. Idempotent.
IF NOT EXISTS (SELECT 1 FROM dbo.KB_PlatformRoles WHERE NormalizedName = N'PLATFORMADMINISTRATOR')
    INSERT dbo.KB_PlatformRoles (Name, NormalizedName, ConcurrencyStamp)
    VALUES (N'PlatformAdministrator', N'PLATFORMADMINISTRATOR', CONVERT (NVARCHAR (36), NEWID()));
