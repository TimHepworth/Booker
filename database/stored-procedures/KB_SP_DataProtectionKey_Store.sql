CREATE OR ALTER PROCEDURE dbo.KB_SP_DataProtectionKey_Store
    @FriendlyName  NVARCHAR (256),
    @XmlData       NVARCHAR (MAX)
AS
/*  Purpose : Persist a new data protection key. */
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    INSERT dbo.KB_DataProtectionKeys (FriendlyName, XmlData) VALUES (@FriendlyName, @XmlData);
END
