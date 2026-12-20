/*
Post-deployment script. Runs after every dacpac publish, under the deployment identity.
All scripts it includes must be idempotent. Each one is journalled in KB_SchemaVersions
(migrations under /migrations will check the journal and run once).
*/
:r .\seed\001_Roles_Permissions.sql
GO
:r .\seed\002_PlatformRoles.sql
GO
:r .\security\Grants.sql
GO
MERGE dbo.KB_SchemaVersions AS target
USING (VALUES (N'seed/001_Roles_Permissions.sql', 'Seed'),
              (N'seed/002_PlatformRoles.sql', 'Seed'),
              (N'security/Grants.sql', 'Seed')) AS source (ScriptName, ScriptKind)
    ON target.ScriptName = source.ScriptName
WHEN MATCHED THEN
    UPDATE SET LastAppliedUtc = SYSUTCDATETIME(), AppliedCount = target.AppliedCount + 1
WHEN NOT MATCHED THEN
    INSERT (ScriptName, ScriptKind) VALUES (source.ScriptName, source.ScriptKind);
GO
