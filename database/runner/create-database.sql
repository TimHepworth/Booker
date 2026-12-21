/*
Creates the database if it does not exist. Run against master by the migrator's --create option.
SQLCMD variable: DatabaseName.
*/
IF DB_ID(N'$(DatabaseName)') IS NULL
BEGIN
    DECLARE @create NVARCHAR (400) = N'CREATE DATABASE ' + QUOTENAME(N'$(DatabaseName)') + N' COLLATE Latin1_General_100_CI_AS_SC_UTF8;';
    EXEC (@create);
END
GO
