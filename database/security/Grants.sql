-- Grants EXECUTE on every KB_SP_ procedure, and on every KB_TT_ table type (needed to pass
-- table-valued parameters), to the application role, and nothing else.
-- Deployment-time script, run by tools/Booker.DbMigrate on every update under the deployment identity.
-- Dynamic SQL is used here only because GRANT cannot take a variable object name; runtime
-- procedures never use dynamic SQL (ADR-010).
DECLARE @ProcName SYSNAME;
DECLARE @Sql NVARCHAR (400);
DECLARE ProcCursor CURSOR LOCAL FAST_FORWARD FOR
    SELECT p.name FROM sys.procedures AS p
     WHERE p.schema_id = SCHEMA_ID(N'dbo') AND p.name LIKE N'KB[_]SP[_]%';
OPEN ProcCursor;
FETCH NEXT FROM ProcCursor INTO @ProcName;
WHILE @@FETCH_STATUS = 0
BEGIN
    SET @Sql = N'GRANT EXECUTE ON dbo.' + QUOTENAME(@ProcName) + N' TO kb_app_executor;';
    EXEC sys.sp_executesql @Sql;
    FETCH NEXT FROM ProcCursor INTO @ProcName;
END
CLOSE ProcCursor;
DEALLOCATE ProcCursor;

DECLARE @TypeName SYSNAME;
DECLARE TypeCursor CURSOR LOCAL FAST_FORWARD FOR
    SELECT t.name FROM sys.table_types AS t
     WHERE t.schema_id = SCHEMA_ID(N'dbo') AND t.name LIKE N'KB[_]TT[_]%';
OPEN TypeCursor;
FETCH NEXT FROM TypeCursor INTO @TypeName;
WHILE @@FETCH_STATUS = 0
BEGIN
    SET @Sql = N'GRANT EXECUTE ON TYPE::dbo.' + QUOTENAME(@TypeName) + N' TO kb_app_executor;';
    EXEC sys.sp_executesql @Sql;
    FETCH NEXT FROM TypeCursor INTO @TypeName;
END
CLOSE TypeCursor;
DEALLOCATE TypeCursor;
