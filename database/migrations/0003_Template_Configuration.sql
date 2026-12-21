/*
0003: Template configuration (Phase 2). Categories, industries, capabilities, versioned diary templates
and their relational contents, terminology, translations, tenant overrides and custom fields.
See docs/TEMPLATE_SCHEMA.md and docs/DATABASE.md §4.2.
*/

-- Reference data ------------------------------------------------------------------------------

CREATE TABLE dbo.KB_BusinessCategories
(
    BusinessCategoryId  SMALLINT      NOT NULL,
    Code                VARCHAR (50)  NOT NULL,
    SortOrder           SMALLINT      NOT NULL,
    IsActive            BIT           NOT NULL CONSTRAINT DF_KB_BusinessCategories_IsActive DEFAULT 1,
    CONSTRAINT PK_KB_BusinessCategories PRIMARY KEY CLUSTERED (BusinessCategoryId),
    CONSTRAINT UQ_KB_BusinessCategories_Code UNIQUE (Code)
);
GO

CREATE TABLE dbo.KB_Capabilities
(
    CapabilityId            SMALLINT      NOT NULL,
    Code                    VARCHAR (50)  NOT NULL,
    ParameterSchemaVersion  VARCHAR (10)  NOT NULL,
    IsActive                BIT           NOT NULL CONSTRAINT DF_KB_Capabilities_IsActive DEFAULT 1,
    CONSTRAINT PK_KB_Capabilities PRIMARY KEY CLUSTERED (CapabilityId),
    CONSTRAINT UQ_KB_Capabilities_Code UNIQUE (Code)
);
GO

CREATE TABLE dbo.KB_CapabilityFeatureRequirements
(
    CapabilityId  SMALLINT      NOT NULL,
    FeatureKey    VARCHAR (50)  NOT NULL,
    CONSTRAINT PK_KB_CapabilityFeatureRequirements PRIMARY KEY CLUSTERED (CapabilityId, FeatureKey),
    CONSTRAINT FK_KB_CapabilityFeatureRequirements_Capability FOREIGN KEY (CapabilityId) REFERENCES dbo.KB_Capabilities (CapabilityId)
);
GO

-- Templates -----------------------------------------------------------------------------------

CREATE TABLE dbo.KB_DiaryTemplates
(
    TemplateId                 INT           IDENTITY (1, 1) NOT NULL,
    Code                       VARCHAR (100) NOT NULL,
    BusinessCategoryId         SMALLINT      NOT NULL,
    CurrentPublishedVersionId  INT           NULL,
    CreatedUtc                 DATETIME2 (0) NOT NULL CONSTRAINT DF_KB_DiaryTemplates_CreatedUtc DEFAULT SYSUTCDATETIME(),
    CONSTRAINT PK_KB_DiaryTemplates PRIMARY KEY CLUSTERED (TemplateId),
    CONSTRAINT UQ_KB_DiaryTemplates_Code UNIQUE (Code),
    CONSTRAINT FK_KB_DiaryTemplates_Category FOREIGN KEY (BusinessCategoryId) REFERENCES dbo.KB_BusinessCategories (BusinessCategoryId)
);
GO

CREATE TABLE dbo.KB_DiaryTemplateVersions
(
    TemplateVersionId           INT              IDENTITY (1, 1) NOT NULL,
    TemplateId                  INT              NOT NULL,
    VersionNumber               INT              NOT NULL,
    SchemaVersion               VARCHAR (10)     NOT NULL,
    StatusCode                  VARCHAR (20)     NOT NULL CONSTRAINT DF_KB_DiaryTemplateVersions_StatusCode DEFAULT 'Draft',
    DefaultDiaryView            VARCHAR (10)     NOT NULL,
    MobileDefaultView           VARCHAR (10)     NOT NULL,
    DiaryColumnType             VARCHAR (10)     NOT NULL,
    DefaultDurationMinutes      SMALLINT         NOT NULL,
    SlotIntervalMinutes         TINYINT          NOT NULL,
    DayStartLocal               TIME (0)         NOT NULL,
    DayEndLocal                 TIME (0)         NOT NULL,
    MinNoticeMinutes            INT              NOT NULL,
    MaxAdvanceDays              SMALLINT         NOT NULL,
    CancellationNoticeMinutes   INT              NOT NULL,
    DefaultInitialStatus        VARCHAR (20)     NOT NULL,
    PublicInitialStatus         VARCHAR (20)     NOT NULL,
    AllowDoubleBookingByStaff   BIT              NOT NULL,
    PublicBookingStepsJson      NVARCHAR (400)   NOT NULL,
    DisplayConfigJson           NVARCHAR (4000)  NOT NULL,
    OverridableJson             NVARCHAR (4000)  NOT NULL,
    SourceJson                  NVARCHAR (MAX)   NOT NULL,
    SourceHash                  BINARY (32)      NOT NULL,
    CreatedUtc                  DATETIME2 (0)    NOT NULL CONSTRAINT DF_KB_DiaryTemplateVersions_CreatedUtc DEFAULT SYSUTCDATETIME(),
    PublishedUtc                DATETIME2 (0)    NULL,
    PublishedByUserId           BIGINT           NULL,
    RetiredUtc                  DATETIME2 (0)    NULL,
    CONSTRAINT PK_KB_DiaryTemplateVersions PRIMARY KEY CLUSTERED (TemplateVersionId),
    CONSTRAINT UQ_KB_DiaryTemplateVersions_Template_Version UNIQUE (TemplateId, VersionNumber),
    CONSTRAINT FK_KB_DiaryTemplateVersions_Template FOREIGN KEY (TemplateId) REFERENCES dbo.KB_DiaryTemplates (TemplateId),
    CONSTRAINT CK_KB_DiaryTemplateVersions_Status CHECK (StatusCode IN ('Draft', 'Published', 'Retired')),
    CONSTRAINT CK_KB_DiaryTemplateVersions_View CHECK (DefaultDiaryView IN ('Day', 'Week', 'Month', 'Agenda') AND MobileDefaultView IN ('Day', 'Agenda')),
    CONSTRAINT CK_KB_DiaryTemplateVersions_Column CHECK (DiaryColumnType IN ('Staff', 'Resource', 'Location', 'None')),
    CONSTRAINT CK_KB_DiaryTemplateVersions_InitialStatus CHECK (DefaultInitialStatus IN ('Confirmed', 'Pending') AND PublicInitialStatus IN ('Confirmed', 'Pending')),
    CONSTRAINT CK_KB_DiaryTemplateVersions_Json CHECK (ISJSON(PublicBookingStepsJson) = 1 AND ISJSON(DisplayConfigJson) = 1 AND ISJSON(OverridableJson) = 1 AND ISJSON(SourceJson) = 1),
    CONSTRAINT CK_KB_DiaryTemplateVersions_Day CHECK (DayEndLocal > DayStartLocal)
);
GO

ALTER TABLE dbo.KB_DiaryTemplates
    ADD CONSTRAINT FK_KB_DiaryTemplates_CurrentVersion FOREIGN KEY (CurrentPublishedVersionId) REFERENCES dbo.KB_DiaryTemplateVersions (TemplateVersionId);
GO

CREATE TABLE dbo.KB_Industries
(
    IndustryId          SMALLINT      NOT NULL,
    Code                VARCHAR (50)  NOT NULL,
    BusinessCategoryId  SMALLINT      NOT NULL,
    DefaultTemplateId   INT           NULL,
    SortOrder           SMALLINT      NOT NULL,
    IsActive            BIT           NOT NULL CONSTRAINT DF_KB_Industries_IsActive DEFAULT 1,
    CONSTRAINT PK_KB_Industries PRIMARY KEY CLUSTERED (IndustryId),
    CONSTRAINT UQ_KB_Industries_Code UNIQUE (Code),
    CONSTRAINT FK_KB_Industries_Category FOREIGN KEY (BusinessCategoryId) REFERENCES dbo.KB_BusinessCategories (BusinessCategoryId),
    CONSTRAINT FK_KB_Industries_DefaultTemplate FOREIGN KEY (DefaultTemplateId) REFERENCES dbo.KB_DiaryTemplates (TemplateId)
);
GO

CREATE TABLE dbo.KB_DiaryTemplateFeatures
(
    TemplateVersionId  INT              NOT NULL,
    CapabilityId       SMALLINT         NOT NULL,
    IsEnabled          BIT              NOT NULL,
    ParametersJson     NVARCHAR (4000)  NOT NULL,
    CONSTRAINT PK_KB_DiaryTemplateFeatures PRIMARY KEY CLUSTERED (TemplateVersionId, CapabilityId),
    CONSTRAINT FK_KB_DiaryTemplateFeatures_Version FOREIGN KEY (TemplateVersionId) REFERENCES dbo.KB_DiaryTemplateVersions (TemplateVersionId),
    CONSTRAINT FK_KB_DiaryTemplateFeatures_Capability FOREIGN KEY (CapabilityId) REFERENCES dbo.KB_Capabilities (CapabilityId),
    CONSTRAINT CK_KB_DiaryTemplateFeatures_Json CHECK (ISJSON(ParametersJson) = 1)
);
GO

CREATE TABLE dbo.KB_TemplateDefaultResourceTypes
(
    TemplateVersionId  INT           NOT NULL,
    ResourceTypeKey    VARCHAR (50)  NOT NULL,
    IsPooled           BIT           NOT NULL,
    DefaultCapacity    SMALLINT      NOT NULL,
    SortOrder          SMALLINT      NOT NULL,
    CONSTRAINT PK_KB_TemplateDefaultResourceTypes PRIMARY KEY CLUSTERED (TemplateVersionId, ResourceTypeKey),
    CONSTRAINT FK_KB_TemplateDefaultResourceTypes_Version FOREIGN KEY (TemplateVersionId) REFERENCES dbo.KB_DiaryTemplateVersions (TemplateVersionId)
);
GO

CREATE TABLE dbo.KB_TemplateDefaultServices
(
    TemplateVersionId   INT              NOT NULL,
    ServiceKey          VARCHAR (50)     NOT NULL,
    DurationMinutes     SMALLINT         NOT NULL,
    PricingMode         VARCHAR (10)     NOT NULL,
    PriceAmount         DECIMAL (19, 4)  NULL,
    PreparationMinutes  SMALLINT         NOT NULL,
    CleanupMinutes      SMALLINT         NOT NULL,
    Capacity            SMALLINT         NOT NULL,
    SortOrder           SMALLINT         NOT NULL,
    CONSTRAINT PK_KB_TemplateDefaultServices PRIMARY KEY CLUSTERED (TemplateVersionId, ServiceKey),
    CONSTRAINT FK_KB_TemplateDefaultServices_Version FOREIGN KEY (TemplateVersionId) REFERENCES dbo.KB_DiaryTemplateVersions (TemplateVersionId),
    CONSTRAINT CK_KB_TemplateDefaultServices_PricingMode CHECK (PricingMode IN ('Fixed', 'PerHour', 'Free'))
);
GO

CREATE TABLE dbo.KB_TemplateServiceRequirements
(
    TemplateVersionId  INT           NOT NULL,
    ServiceKey         VARCHAR (50)  NOT NULL,
    Ordinal            TINYINT       NOT NULL,
    RequirementKind    VARCHAR (10)  NOT NULL,
    ResourceTypeKey    VARCHAR (50)  NULL,
    Quantity           TINYINT       NOT NULL,
    CONSTRAINT PK_KB_TemplateServiceRequirements PRIMARY KEY CLUSTERED (TemplateVersionId, ServiceKey, Ordinal),
    CONSTRAINT FK_KB_TemplateServiceRequirements_Service FOREIGN KEY (TemplateVersionId, ServiceKey) REFERENCES dbo.KB_TemplateDefaultServices (TemplateVersionId, ServiceKey),
    CONSTRAINT FK_KB_TemplateServiceRequirements_ResourceType FOREIGN KEY (TemplateVersionId, ResourceTypeKey) REFERENCES dbo.KB_TemplateDefaultResourceTypes (TemplateVersionId, ResourceTypeKey),
    CONSTRAINT CK_KB_TemplateServiceRequirements_Kind CHECK (RequirementKind IN ('Staff', 'Resource'))
);
GO

CREATE TABLE dbo.KB_TemplateFieldDefinitions
(
    TemplateVersionId    INT              NOT NULL,
    EntityType           VARCHAR (20)     NOT NULL,
    FieldKey             VARCHAR (50)     NOT NULL,
    DataType             VARCHAR (20)     NOT NULL,
    IsRequired           BIT              NOT NULL,
    MaxLength            SMALLINT         NULL,
    MinValue             DECIMAL (19, 4)  NULL,
    MaxValue             DECIMAL (19, 4)  NULL,
    CountsAsAttendees    BIT              NOT NULL,
    ShowInDiary          BIT              NOT NULL,
    ShowInPublicBooking  BIT              NOT NULL,
    SortOrder            SMALLINT         NOT NULL,
    CONSTRAINT PK_KB_TemplateFieldDefinitions PRIMARY KEY CLUSTERED (TemplateVersionId, EntityType, FieldKey),
    CONSTRAINT FK_KB_TemplateFieldDefinitions_Version FOREIGN KEY (TemplateVersionId) REFERENCES dbo.KB_DiaryTemplateVersions (TemplateVersionId),
    CONSTRAINT CK_KB_TemplateFieldDefinitions_Entity CHECK (EntityType IN ('Customer', 'Appointment', 'ServiceRecipient', 'Resource', 'Staff')),
    CONSTRAINT CK_KB_TemplateFieldDefinitions_Type CHECK (DataType IN ('Text', 'MultilineText', 'Number', 'Date', 'Boolean', 'Choice'))
);
GO

CREATE TABLE dbo.KB_TemplateFieldOptions
(
    TemplateVersionId  INT           NOT NULL,
    EntityType         VARCHAR (20)  NOT NULL,
    FieldKey           VARCHAR (50)  NOT NULL,
    OptionKey          VARCHAR (50)  NOT NULL,
    SortOrder          SMALLINT      NOT NULL,
    CONSTRAINT PK_KB_TemplateFieldOptions PRIMARY KEY CLUSTERED (TemplateVersionId, EntityType, FieldKey, OptionKey),
    CONSTRAINT FK_KB_TemplateFieldOptions_Field FOREIGN KEY (TemplateVersionId, EntityType, FieldKey) REFERENCES dbo.KB_TemplateFieldDefinitions (TemplateVersionId, EntityType, FieldKey)
);
GO

CREATE TABLE dbo.KB_TemplateStatuses
(
    TemplateVersionId  INT           NOT NULL,
    StatusCode         VARCHAR (50)  NOT NULL,
    BaseStatusCode     VARCHAR (20)  NOT NULL,
    ColourKey          VARCHAR (20)  NOT NULL,
    SortOrder          SMALLINT      NOT NULL,
    CONSTRAINT PK_KB_TemplateStatuses PRIMARY KEY CLUSTERED (TemplateVersionId, StatusCode),
    CONSTRAINT FK_KB_TemplateStatuses_Version FOREIGN KEY (TemplateVersionId) REFERENCES dbo.KB_DiaryTemplateVersions (TemplateVersionId)
);
GO

-- Terminology and translations (stored separately from templates, spec §13) ----------------------

-- Template-version and industry scope. Tenant overrides have their own table with a real FK (KB_TenantTerminology).
CREATE TABLE dbo.KB_IndustryTerminology
(
    TerminologyId  INT            IDENTITY (1, 1) NOT NULL,
    ScopeCode      VARCHAR (20)   NOT NULL,
    ScopeId        INT            NOT NULL,
    TermKey        VARCHAR (100)  NOT NULL,
    Culture        VARCHAR (10)   NOT NULL,
    Singular       NVARCHAR (100) NOT NULL,
    Plural         NVARCHAR (100) NOT NULL,
    CONSTRAINT PK_KB_IndustryTerminology PRIMARY KEY CLUSTERED (TerminologyId),
    CONSTRAINT UQ_KB_IndustryTerminology_Scope_Term UNIQUE (ScopeCode, ScopeId, TermKey, Culture),
    CONSTRAINT CK_KB_IndustryTerminology_Scope CHECK (ScopeCode IN ('TemplateVersion', 'Industry'))
);
GO

CREATE TABLE dbo.KB_Translations
(
    TranslationId  INT            IDENTITY (1, 1) NOT NULL,
    ScopeCode      VARCHAR (20)   NOT NULL,
    ScopeId        INT            NOT NULL,
    TextKey        VARCHAR (200)  NOT NULL,
    Culture        VARCHAR (10)   NOT NULL,
    TextValue      NVARCHAR (400) NOT NULL,
    CONSTRAINT PK_KB_Translations PRIMARY KEY CLUSTERED (TranslationId),
    CONSTRAINT UQ_KB_Translations_Scope_Key UNIQUE (ScopeCode, ScopeId, TextKey, Culture),
    -- Platform: categories and industries (ScopeId 0). TemplateVersion: a template's own texts.
    CONSTRAINT CK_KB_Translations_Scope CHECK (ScopeCode IN ('Platform', 'TemplateVersion'))
);
GO

-- Tenants pin an industry and a template version --------------------------------------------------

ALTER TABLE dbo.KB_Tenants ADD
    IndustryId         SMALLINT NULL CONSTRAINT FK_KB_Tenants_Industry REFERENCES dbo.KB_Industries (IndustryId),
    TemplateVersionId  INT      NULL CONSTRAINT FK_KB_Tenants_TemplateVersion REFERENCES dbo.KB_DiaryTemplateVersions (TemplateVersionId);
GO

-- Tenant overrides ---------------------------------------------------------------------------------

-- One row per overridden template path (for example "capabilities.Buffers.cleanupMinutes").
-- Paths and values are validated in C# against the template's overridable list and rules before saving.
CREATE TABLE dbo.KB_TenantTemplateOverrides
(
    TenantId          INT             NOT NULL,
    OverridePath      VARCHAR (200)   NOT NULL,
    ValueJson         NVARCHAR (400)  NOT NULL,
    ModifiedUtc       DATETIME2 (0)   NOT NULL CONSTRAINT DF_KB_TenantTemplateOverrides_ModifiedUtc DEFAULT SYSUTCDATETIME(),
    ModifiedByUserId  BIGINT          NOT NULL,
    CONSTRAINT PK_KB_TenantTemplateOverrides PRIMARY KEY CLUSTERED (TenantId, OverridePath),
    CONSTRAINT FK_KB_TenantTemplateOverrides_Tenant FOREIGN KEY (TenantId) REFERENCES dbo.KB_Tenants (TenantId),
    -- One JSON value of any kind (number, string, true/false, object or array). Wrapping it in an object keeps this
    -- check on the one-argument ISJSON, which works below compatibility level 160 (ISJSON(x, VALUE) needs 160).
    CONSTRAINT CK_KB_TenantTemplateOverrides_Json CHECK (ISJSON(N'{"v":' + ValueJson + N'}') = 1)
);
GO

CREATE TABLE dbo.KB_TenantTerminology
(
    TenantId          INT            NOT NULL,
    TermKey           VARCHAR (100)  NOT NULL,
    Culture           VARCHAR (10)   NOT NULL,
    Singular          NVARCHAR (100) NOT NULL,
    Plural            NVARCHAR (100) NOT NULL,
    ModifiedUtc       DATETIME2 (0)  NOT NULL CONSTRAINT DF_KB_TenantTerminology_ModifiedUtc DEFAULT SYSUTCDATETIME(),
    ModifiedByUserId  BIGINT         NOT NULL,
    CONSTRAINT PK_KB_TenantTerminology PRIMARY KEY CLUSTERED (TenantId, TermKey, Culture),
    CONSTRAINT FK_KB_TenantTerminology_Tenant FOREIGN KEY (TenantId) REFERENCES dbo.KB_Tenants (TenantId)
);
GO

-- Custom fields (tenant-owned, seeded from the template, editable by the business) -----------------

CREATE TABLE dbo.KB_CustomFieldDefinitions
(
    TenantId                 INT              NOT NULL,
    CustomFieldDefinitionId  INT              IDENTITY (1, 1) NOT NULL,
    EntityType               VARCHAR (20)     NOT NULL,
    FieldKey                 VARCHAR (50)     NOT NULL,
    DataType                 VARCHAR (20)     NOT NULL,
    IsRequired               BIT              NOT NULL,
    MaxLength                SMALLINT         NULL,
    MinValue                 DECIMAL (19, 4)  NULL,
    MaxValue                 DECIMAL (19, 4)  NULL,
    CountsAsAttendees        BIT              NOT NULL,
    ShowInDiary              BIT              NOT NULL,
    ShowInPublicBooking      BIT              NOT NULL,
    SortOrder                SMALLINT         NOT NULL,
    IsActive                 BIT              NOT NULL CONSTRAINT DF_KB_CustomFieldDefinitions_IsActive DEFAULT 1,
    SourceTemplateVersionId  INT              NULL,
    RowVersion               ROWVERSION       NOT NULL,
    CONSTRAINT PK_KB_CustomFieldDefinitions PRIMARY KEY CLUSTERED (TenantId, CustomFieldDefinitionId),
    CONSTRAINT UQ_KB_CustomFieldDefinitions_Key UNIQUE (TenantId, EntityType, FieldKey),
    CONSTRAINT FK_KB_CustomFieldDefinitions_Tenant FOREIGN KEY (TenantId) REFERENCES dbo.KB_Tenants (TenantId),
    CONSTRAINT FK_KB_CustomFieldDefinitions_Template FOREIGN KEY (SourceTemplateVersionId) REFERENCES dbo.KB_DiaryTemplateVersions (TemplateVersionId),
    CONSTRAINT CK_KB_CustomFieldDefinitions_Entity CHECK (EntityType IN ('Customer', 'Appointment', 'ServiceRecipient', 'Resource', 'Staff')),
    CONSTRAINT CK_KB_CustomFieldDefinitions_Type CHECK (DataType IN ('Text', 'MultilineText', 'Number', 'Date', 'Boolean', 'Choice')),
    CONSTRAINT CK_KB_CustomFieldDefinitions_Range CHECK (MinValue IS NULL OR MaxValue IS NULL OR MinValue <= MaxValue)
);
GO

CREATE TABLE dbo.KB_CustomFieldLabels
(
    TenantId                 INT            NOT NULL,
    CustomFieldDefinitionId  INT            NOT NULL,
    Culture                  VARCHAR (10)   NOT NULL,
    Label                    NVARCHAR (200) NOT NULL,
    CONSTRAINT PK_KB_CustomFieldLabels PRIMARY KEY CLUSTERED (TenantId, CustomFieldDefinitionId, Culture),
    CONSTRAINT FK_KB_CustomFieldLabels_Definition FOREIGN KEY (TenantId, CustomFieldDefinitionId) REFERENCES dbo.KB_CustomFieldDefinitions (TenantId, CustomFieldDefinitionId)
);
GO

CREATE TABLE dbo.KB_CustomFieldOptions
(
    TenantId                 INT           NOT NULL,
    CustomFieldOptionId      INT           IDENTITY (1, 1) NOT NULL,
    CustomFieldDefinitionId  INT           NOT NULL,
    OptionKey                VARCHAR (50)  NOT NULL,
    SortOrder                SMALLINT      NOT NULL,
    IsActive                 BIT           NOT NULL CONSTRAINT DF_KB_CustomFieldOptions_IsActive DEFAULT 1,
    CONSTRAINT PK_KB_CustomFieldOptions PRIMARY KEY CLUSTERED (TenantId, CustomFieldOptionId),
    CONSTRAINT UQ_KB_CustomFieldOptions_Key UNIQUE (TenantId, CustomFieldDefinitionId, OptionKey),
    -- Lets values reference an option of the same definition and tenant.
    CONSTRAINT UQ_KB_CustomFieldOptions_Definition_Option UNIQUE (TenantId, CustomFieldDefinitionId, CustomFieldOptionId),
    CONSTRAINT FK_KB_CustomFieldOptions_Definition FOREIGN KEY (TenantId, CustomFieldDefinitionId) REFERENCES dbo.KB_CustomFieldDefinitions (TenantId, CustomFieldDefinitionId)
);
GO

CREATE TABLE dbo.KB_CustomFieldOptionLabels
(
    TenantId             INT            NOT NULL,
    CustomFieldOptionId  INT            NOT NULL,
    Culture              VARCHAR (10)   NOT NULL,
    Label                NVARCHAR (200) NOT NULL,
    CONSTRAINT PK_KB_CustomFieldOptionLabels PRIMARY KEY CLUSTERED (TenantId, CustomFieldOptionId, Culture),
    CONSTRAINT FK_KB_CustomFieldOptionLabels_Option FOREIGN KEY (TenantId, CustomFieldOptionId) REFERENCES dbo.KB_CustomFieldOptions (TenantId, CustomFieldOptionId)
);
GO

-- EntityId refers to the entity named by the definition's EntityType (customers, appointments and so
-- on arrive in later phases); the owning procedures check it belongs to the same tenant.
CREATE TABLE dbo.KB_CustomFieldValues
(
    TenantId                 INT               NOT NULL,
    CustomFieldValueId       BIGINT            IDENTITY (1, 1) NOT NULL,
    CustomFieldDefinitionId  INT               NOT NULL,
    EntityId                 BIGINT            NOT NULL,
    ValueText                NVARCHAR (4000)   NULL,
    ValueNumber              DECIMAL (19, 4)   NULL,
    ValueDate                DATE              NULL,
    ValueBit                 BIT               NULL,
    CustomFieldOptionId      INT               NULL,
    ModifiedUtc              DATETIME2 (0)     NOT NULL CONSTRAINT DF_KB_CustomFieldValues_ModifiedUtc DEFAULT SYSUTCDATETIME(),
    CONSTRAINT PK_KB_CustomFieldValues PRIMARY KEY CLUSTERED (TenantId, CustomFieldValueId),
    CONSTRAINT UQ_KB_CustomFieldValues_Definition_Entity UNIQUE (TenantId, CustomFieldDefinitionId, EntityId),
    CONSTRAINT FK_KB_CustomFieldValues_Definition FOREIGN KEY (TenantId, CustomFieldDefinitionId) REFERENCES dbo.KB_CustomFieldDefinitions (TenantId, CustomFieldDefinitionId),
    CONSTRAINT FK_KB_CustomFieldValues_Option FOREIGN KEY (TenantId, CustomFieldDefinitionId, CustomFieldOptionId) REFERENCES dbo.KB_CustomFieldOptions (TenantId, CustomFieldDefinitionId, CustomFieldOptionId),
    -- Exactly one typed value column is used.
    CONSTRAINT CK_KB_CustomFieldValues_OneValue CHECK (
        (CASE WHEN ValueText IS NULL THEN 0 ELSE 1 END) + (CASE WHEN ValueNumber IS NULL THEN 0 ELSE 1 END) +
        (CASE WHEN ValueDate IS NULL THEN 0 ELSE 1 END) + (CASE WHEN ValueBit IS NULL THEN 0 ELSE 1 END) +
        (CASE WHEN CustomFieldOptionId IS NULL THEN 0 ELSE 1 END) = 1)
);
GO

CREATE INDEX IX_KB_CustomFieldValues_Entity ON dbo.KB_CustomFieldValues (TenantId, EntityId) INCLUDE (CustomFieldDefinitionId);
CREATE INDEX IX_KB_Industries_Category ON dbo.KB_Industries (BusinessCategoryId) INCLUDE (Code, DefaultTemplateId, SortOrder, IsActive);
GO

-- Table types used by the template and custom field procedures --------------------------------------

CREATE TYPE dbo.KB_TT_CultureText AS TABLE
(
    Culture  VARCHAR (10)   NOT NULL,
    TextKey  VARCHAR (200)  NOT NULL,
    TextValue NVARCHAR (400) NOT NULL,
    PRIMARY KEY (Culture, TextKey)
);
GO

CREATE TYPE dbo.KB_TT_FieldOption AS TABLE
(
    OptionKey  VARCHAR (50)   NOT NULL,
    SortOrder  SMALLINT       NOT NULL,
    Culture    VARCHAR (10)   NOT NULL,
    Label      NVARCHAR (200) NOT NULL,
    PRIMARY KEY (OptionKey, Culture)
);
GO

-- Published template versions are immutable (TEMPLATE_SCHEMA §6) -------------------------------------
-- The procedures refuse such changes with error 50410; these triggers back that up for any other path.

CREATE TRIGGER dbo.KB_TR_DiaryTemplateVersions_Immutable ON dbo.KB_DiaryTemplateVersions
AFTER UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    -- Allowed on a published version: Published -> Retired only (StatusCode and RetiredUtc).
    IF EXISTS (
        SELECT 1
          FROM deleted AS d
          LEFT JOIN inserted AS i ON i.TemplateVersionId = d.TemplateVersionId
         WHERE d.StatusCode IN ('Published', 'Retired')
           AND (i.TemplateVersionId IS NULL
                OR d.StatusCode = 'Retired'
                OR i.StatusCode <> 'Retired'
                OR i.TemplateId <> d.TemplateId OR i.VersionNumber <> d.VersionNumber OR i.SchemaVersion <> d.SchemaVersion
                OR i.DefaultDiaryView <> d.DefaultDiaryView OR i.MobileDefaultView <> d.MobileDefaultView
                OR i.DiaryColumnType <> d.DiaryColumnType OR i.DefaultDurationMinutes <> d.DefaultDurationMinutes
                OR i.SlotIntervalMinutes <> d.SlotIntervalMinutes OR i.DayStartLocal <> d.DayStartLocal OR i.DayEndLocal <> d.DayEndLocal
                OR i.MinNoticeMinutes <> d.MinNoticeMinutes OR i.MaxAdvanceDays <> d.MaxAdvanceDays
                OR i.CancellationNoticeMinutes <> d.CancellationNoticeMinutes OR i.DefaultInitialStatus <> d.DefaultInitialStatus
                OR i.PublicInitialStatus <> d.PublicInitialStatus OR i.AllowDoubleBookingByStaff <> d.AllowDoubleBookingByStaff
                OR i.PublicBookingStepsJson <> d.PublicBookingStepsJson OR i.DisplayConfigJson <> d.DisplayConfigJson
                OR i.OverridableJson <> d.OverridableJson OR i.SourceJson <> d.SourceJson OR i.SourceHash <> d.SourceHash
                OR i.PublishedUtc <> d.PublishedUtc OR i.PublishedByUserId <> d.PublishedByUserId))
        THROW 50410, N'TemplateVersionImmutable', 1;
END
GO

-- One trigger per child table: no row of a published or retired version may be added, changed or removed.
CREATE TRIGGER dbo.KB_TR_DiaryTemplateFeatures_Immutable ON dbo.KB_DiaryTemplateFeatures AFTER INSERT, UPDATE, DELETE AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM (SELECT TemplateVersionId FROM inserted UNION SELECT TemplateVersionId FROM deleted) AS x
               JOIN dbo.KB_DiaryTemplateVersions AS v ON v.TemplateVersionId = x.TemplateVersionId WHERE v.StatusCode <> 'Draft')
        THROW 50410, N'TemplateVersionImmutable', 1;
END
GO
CREATE TRIGGER dbo.KB_TR_TemplateDefaultResourceTypes_Immutable ON dbo.KB_TemplateDefaultResourceTypes AFTER INSERT, UPDATE, DELETE AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM (SELECT TemplateVersionId FROM inserted UNION SELECT TemplateVersionId FROM deleted) AS x
               JOIN dbo.KB_DiaryTemplateVersions AS v ON v.TemplateVersionId = x.TemplateVersionId WHERE v.StatusCode <> 'Draft')
        THROW 50410, N'TemplateVersionImmutable', 1;
END
GO
CREATE TRIGGER dbo.KB_TR_TemplateDefaultServices_Immutable ON dbo.KB_TemplateDefaultServices AFTER INSERT, UPDATE, DELETE AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM (SELECT TemplateVersionId FROM inserted UNION SELECT TemplateVersionId FROM deleted) AS x
               JOIN dbo.KB_DiaryTemplateVersions AS v ON v.TemplateVersionId = x.TemplateVersionId WHERE v.StatusCode <> 'Draft')
        THROW 50410, N'TemplateVersionImmutable', 1;
END
GO
CREATE TRIGGER dbo.KB_TR_TemplateServiceRequirements_Immutable ON dbo.KB_TemplateServiceRequirements AFTER INSERT, UPDATE, DELETE AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM (SELECT TemplateVersionId FROM inserted UNION SELECT TemplateVersionId FROM deleted) AS x
               JOIN dbo.KB_DiaryTemplateVersions AS v ON v.TemplateVersionId = x.TemplateVersionId WHERE v.StatusCode <> 'Draft')
        THROW 50410, N'TemplateVersionImmutable', 1;
END
GO
CREATE TRIGGER dbo.KB_TR_TemplateFieldDefinitions_Immutable ON dbo.KB_TemplateFieldDefinitions AFTER INSERT, UPDATE, DELETE AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM (SELECT TemplateVersionId FROM inserted UNION SELECT TemplateVersionId FROM deleted) AS x
               JOIN dbo.KB_DiaryTemplateVersions AS v ON v.TemplateVersionId = x.TemplateVersionId WHERE v.StatusCode <> 'Draft')
        THROW 50410, N'TemplateVersionImmutable', 1;
END
GO
CREATE TRIGGER dbo.KB_TR_TemplateFieldOptions_Immutable ON dbo.KB_TemplateFieldOptions AFTER INSERT, UPDATE, DELETE AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM (SELECT TemplateVersionId FROM inserted UNION SELECT TemplateVersionId FROM deleted) AS x
               JOIN dbo.KB_DiaryTemplateVersions AS v ON v.TemplateVersionId = x.TemplateVersionId WHERE v.StatusCode <> 'Draft')
        THROW 50410, N'TemplateVersionImmutable', 1;
END
GO
CREATE TRIGGER dbo.KB_TR_TemplateStatuses_Immutable ON dbo.KB_TemplateStatuses AFTER INSERT, UPDATE, DELETE AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM (SELECT TemplateVersionId FROM inserted UNION SELECT TemplateVersionId FROM deleted) AS x
               JOIN dbo.KB_DiaryTemplateVersions AS v ON v.TemplateVersionId = x.TemplateVersionId WHERE v.StatusCode <> 'Draft')
        THROW 50410, N'TemplateVersionImmutable', 1;
END
GO
CREATE TRIGGER dbo.KB_TR_IndustryTerminology_Immutable ON dbo.KB_IndustryTerminology AFTER INSERT, UPDATE, DELETE AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM (SELECT ScopeCode, ScopeId FROM inserted UNION SELECT ScopeCode, ScopeId FROM deleted) AS x
               JOIN dbo.KB_DiaryTemplateVersions AS v ON v.TemplateVersionId = x.ScopeId
              WHERE x.ScopeCode = 'TemplateVersion' AND v.StatusCode <> 'Draft')
        THROW 50410, N'TemplateVersionImmutable', 1;
END
GO
CREATE TRIGGER dbo.KB_TR_Translations_Immutable ON dbo.KB_Translations AFTER INSERT, UPDATE, DELETE AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM (SELECT ScopeCode, ScopeId FROM inserted UNION SELECT ScopeCode, ScopeId FROM deleted) AS x
               JOIN dbo.KB_DiaryTemplateVersions AS v ON v.TemplateVersionId = x.ScopeId
              WHERE x.ScopeCode = 'TemplateVersion' AND v.StatusCode <> 'Draft')
        THROW 50410, N'TemplateVersionImmutable', 1;
END
GO
