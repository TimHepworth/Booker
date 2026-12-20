/*
Test-only procedures for exercising the executor. Created by the integration test fixture in the
throwaway test database only; never part of the dacpac (ADR-022).
*/
CREATE PROCEDURE dbo.KB_SP_Test_Echo
    @Number INT,
    @Text   NVARCHAR (50),
    @Doubled INT OUTPUT
AS
BEGIN
    SET NOCOUNT ON;
    SET @Doubled = @Number * 2;
    SELECT @Number AS Number, @Text AS [Text];
    SELECT N'second' AS Marker;
    RETURN 7;
END
GO
CREATE PROCEDURE dbo.KB_SP_Test_SumIds
    @Ids dbo.KB_TT_IdList READONLY
AS
BEGIN
    SET NOCOUNT ON;
    SELECT COUNT(*) AS IdCount, ISNULL(SUM(Id), 0) AS Total FROM @Ids;
END
GO
CREATE PROCEDURE dbo.KB_SP_Test_Delay
    @Seconds INT
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @until DATETIME = DATEADD(SECOND, @Seconds, CAST('00:00:00' AS DATETIME));
    WAITFOR DELAY @until;
END
GO
CREATE PROCEDURE dbo.KB_SP_Test_Raise
    @Number INT
AS
BEGIN
    SET NOCOUNT ON;
    THROW @Number, N'TestReason', 1;
END
GO
CREATE PROCEDURE dbo.KB_SP_Test_RaiseAfterFirstResult
AS
BEGIN
    SET NOCOUNT ON;
    SELECT 1 AS Number;
    THROW 50409, N'Late conflict', 1;
END
GO
GRANT EXECUTE ON dbo.KB_SP_Test_Echo TO kb_app_executor;
GRANT EXECUTE ON dbo.KB_SP_Test_SumIds TO kb_app_executor;
GRANT EXECUTE ON dbo.KB_SP_Test_Delay TO kb_app_executor;
GRANT EXECUTE ON dbo.KB_SP_Test_Raise TO kb_app_executor;
GRANT EXECUTE ON dbo.KB_SP_Test_RaiseAfterFirstResult TO kb_app_executor;
GO
