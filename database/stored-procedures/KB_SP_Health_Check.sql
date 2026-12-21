CREATE OR ALTER PROCEDURE dbo.KB_SP_Health_Check
AS
/*  Purpose : Readiness probe (Phase 15): proves the application login can reach the database and run a procedure,
              and reports the latest migration applied, for deployment verification.
    Tenancy : None; reads no tenant data.
    Result  : DatabaseUtc, LatestMigration (NULL when the journal has none).
*/
BEGIN
    SET NOCOUNT ON;
    SELECT SYSUTCDATETIME() AS DatabaseUtc,
           (SELECT TOP (1) ScriptName FROM dbo.KB_SchemaVersions WHERE ScriptKind = 'Migration' ORDER BY ScriptName DESC) AS LatestMigration;
END
