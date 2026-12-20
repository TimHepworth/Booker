/*
Creates the application runtime login and database user, and adds it to kb_app_executor
(EXECUTE on KB_SP_ procedures only; no table permissions; not db_owner).
Run once per environment as an administrator, with SQLCMD variables:
    sqlcmd -S <server> -d Booker -v AppLogin="booker_app" AppPassword="<strong password>" -i tools/create-app-login.sql
In Azure SQL Database, use a contained user or a managed identity instead of a server login.
*/
IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = N'$(AppLogin)')
BEGIN
    DECLARE @create NVARCHAR (400) = N'CREATE LOGIN ' + QUOTENAME(N'$(AppLogin)') + N' WITH PASSWORD = ' + QUOTENAME(N'$(AppPassword)', '''') + N', CHECK_POLICY = ON;';
    EXEC (@create);
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'$(AppLogin)')
BEGIN
    DECLARE @user NVARCHAR (400) = N'CREATE USER ' + QUOTENAME(N'$(AppLogin)') + N' FOR LOGIN ' + QUOTENAME(N'$(AppLogin)') + N';';
    EXEC (@user);
END
GO
ALTER ROLE kb_app_executor ADD MEMBER [$(AppLogin)];
GO
