CREATE OR ALTER PROCEDURE dbo.KB_SP_DataProtectionKey_List
AS
/*  Purpose : Load the ASP.NET Core data protection key ring. */
BEGIN
    SET NOCOUNT ON;
    SELECT FriendlyName, XmlData FROM dbo.KB_DataProtectionKeys ORDER BY DataProtectionKeyId;
END
