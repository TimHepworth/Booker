CREATE TABLE dbo.KB_DataProtectionKeys
(
    DataProtectionKeyId  INT             IDENTITY (1, 1) NOT NULL,
    FriendlyName         NVARCHAR (256)  NOT NULL,
    XmlData              NVARCHAR (MAX)  NOT NULL,
    CreatedUtc           DATETIME2 (0)   NOT NULL CONSTRAINT DF_KB_DataProtectionKeys_CreatedUtc DEFAULT SYSUTCDATETIME(),
    CONSTRAINT PK_KB_DataProtectionKeys PRIMARY KEY CLUSTERED (DataProtectionKeyId)
);
