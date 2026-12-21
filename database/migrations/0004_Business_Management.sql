/*
0004: Business management (Phase 3). Locations and opening hours, staff and their hours, time off,
services and locations; resource types, resources, availability and closures; service categories,
services and their requirements; customers, contacts, notes and service recipients.
See docs/DATABASE.md §4.3–4.7. Every table is tenant-owned: TenantId leads the key and every
relationship is a composite foreign key that includes TenantId, so rows of two businesses can
never refer to each other.
Recovery: new tables only; to undo before any business data exists, drop them in reverse order.
*/

-- Addresses -----------------------------------------------------------------------------------------
CREATE TABLE dbo.KB_Addresses
(
    TenantId     INT             NOT NULL,
    AddressId    BIGINT          IDENTITY (1, 1) NOT NULL,
    Line1        NVARCHAR (200)  NOT NULL,
    Line2        NVARCHAR (200)  NULL,
    City         NVARCHAR (100)  NOT NULL,
    Region       NVARCHAR (100)  NULL,
    PostalCode   NVARCHAR (20)   NULL,
    CountryCode  CHAR (2)        NOT NULL,
    CONSTRAINT PK_KB_Addresses PRIMARY KEY CLUSTERED (TenantId, AddressId),
    CONSTRAINT FK_KB_Addresses_Tenant FOREIGN KEY (TenantId) REFERENCES dbo.KB_Tenants (TenantId),
    CONSTRAINT CK_KB_Addresses_Country CHECK (CountryCode NOT LIKE '%[^A-Z]%' AND LEN(CountryCode) = 2)
);
GO

-- Locations -----------------------------------------------------------------------------------------
CREATE TABLE dbo.KB_Locations
(
    TenantId          INT               NOT NULL,
    LocationId        INT               IDENTITY (1, 1) NOT NULL,
    PublicId          UNIQUEIDENTIFIER  NOT NULL CONSTRAINT DF_KB_Locations_PublicId DEFAULT NEWSEQUENTIALID(),
    Name              NVARCHAR (200)    NOT NULL,
    AddressId         BIGINT            NULL,
    TimeZoneId        VARCHAR (64)      NOT NULL,
    Phone             NVARCHAR (40)     NULL,
    IsActive          BIT               NOT NULL CONSTRAINT DF_KB_Locations_IsActive DEFAULT 1,
    SortOrder         SMALLINT          NOT NULL CONSTRAINT DF_KB_Locations_SortOrder DEFAULT 0,
    CreatedUtc        DATETIME2 (0)     NOT NULL CONSTRAINT DF_KB_Locations_CreatedUtc DEFAULT SYSUTCDATETIME(),
    CreatedByUserId   BIGINT            NOT NULL,
    ModifiedUtc       DATETIME2 (0)     NULL,
    ModifiedByUserId  BIGINT            NULL,
    RowVersion        ROWVERSION        NOT NULL,
    CONSTRAINT PK_KB_Locations PRIMARY KEY CLUSTERED (TenantId, LocationId),
    CONSTRAINT UQ_KB_Locations_PublicId UNIQUE (PublicId),
    CONSTRAINT FK_KB_Locations_Tenant FOREIGN KEY (TenantId) REFERENCES dbo.KB_Tenants (TenantId),
    CONSTRAINT FK_KB_Locations_Address FOREIGN KEY (TenantId, AddressId) REFERENCES dbo.KB_Addresses (TenantId, AddressId)
);
GO

-- Opening hours: local wall-clock times in the location's time zone. Several rows per day = split hours.
CREATE TABLE dbo.KB_LocationWorkingHours
(
    TenantId                INT       NOT NULL,
    LocationWorkingHoursId  BIGINT    IDENTITY (1, 1) NOT NULL,
    LocationId              INT       NOT NULL,
    DayOfWeek               TINYINT   NOT NULL,
    OpensLocal              TIME (0)  NOT NULL,
    ClosesLocal             TIME (0)  NOT NULL,
    CONSTRAINT PK_KB_LocationWorkingHours PRIMARY KEY CLUSTERED (TenantId, LocationWorkingHoursId),
    CONSTRAINT FK_KB_LocationWorkingHours_Location FOREIGN KEY (TenantId, LocationId) REFERENCES dbo.KB_Locations (TenantId, LocationId),
    -- ISO day numbers: 1 = Monday ... 7 = Sunday.
    CONSTRAINT CK_KB_LocationWorkingHours_Day CHECK (DayOfWeek BETWEEN 1 AND 7),
    CONSTRAINT CK_KB_LocationWorkingHours_Range CHECK (ClosesLocal > OpensLocal)
);
GO

-- Whole-day closures (bank holidays, refurbishment), as local dates in the location's time zone.
CREATE TABLE dbo.KB_LocationClosures
(
    TenantId           INT             NOT NULL,
    LocationClosureId  BIGINT          IDENTITY (1, 1) NOT NULL,
    LocationId         INT             NOT NULL,
    StartDate          DATE            NOT NULL,
    EndDate            DATE            NOT NULL,
    Reason             NVARCHAR (200)  NULL,
    CreatedUtc         DATETIME2 (0)   NOT NULL CONSTRAINT DF_KB_LocationClosures_CreatedUtc DEFAULT SYSUTCDATETIME(),
    CreatedByUserId    BIGINT          NOT NULL,
    CONSTRAINT PK_KB_LocationClosures PRIMARY KEY CLUSTERED (TenantId, LocationClosureId),
    CONSTRAINT FK_KB_LocationClosures_Location FOREIGN KEY (TenantId, LocationId) REFERENCES dbo.KB_Locations (TenantId, LocationId),
    CONSTRAINT CK_KB_LocationClosures_Range CHECK (EndDate >= StartDate)
);
GO

-- Staff ---------------------------------------------------------------------------------------------
-- The staff row is the capacity lock target for staff in the booking engine (Phase 4).
CREATE TABLE dbo.KB_Staff
(
    TenantId          INT               NOT NULL,
    StaffId           INT               IDENTITY (1, 1) NOT NULL,
    PublicId          UNIQUEIDENTIFIER  NOT NULL CONSTRAINT DF_KB_Staff_PublicId DEFAULT NEWSEQUENTIALID(),
    UserId            BIGINT            NULL,
    DisplayName       NVARCHAR (200)    NOT NULL,
    Email             NVARCHAR (256)    NULL,
    Phone             NVARCHAR (40)     NULL,
    ColourKey         VARCHAR (20)      NOT NULL CONSTRAINT DF_KB_Staff_ColourKey DEFAULT 'blue',
    IsBookable        BIT               NOT NULL CONSTRAINT DF_KB_Staff_IsBookable DEFAULT 1,
    IsActive          BIT               NOT NULL CONSTRAINT DF_KB_Staff_IsActive DEFAULT 1,
    SortOrder         SMALLINT          NOT NULL CONSTRAINT DF_KB_Staff_SortOrder DEFAULT 0,
    CreatedUtc        DATETIME2 (0)     NOT NULL CONSTRAINT DF_KB_Staff_CreatedUtc DEFAULT SYSUTCDATETIME(),
    CreatedByUserId   BIGINT            NOT NULL,
    ModifiedUtc       DATETIME2 (0)     NULL,
    ModifiedByUserId  BIGINT            NULL,
    RowVersion        ROWVERSION        NOT NULL,
    CONSTRAINT PK_KB_Staff PRIMARY KEY CLUSTERED (TenantId, StaffId),
    CONSTRAINT UQ_KB_Staff_PublicId UNIQUE (PublicId),
    CONSTRAINT FK_KB_Staff_Tenant FOREIGN KEY (TenantId) REFERENCES dbo.KB_Tenants (TenantId),
    -- A staff member may be linked to a user who belongs to the same business.
    CONSTRAINT FK_KB_Staff_TenantUser FOREIGN KEY (TenantId, UserId) REFERENCES dbo.KB_TenantUsers (TenantId, UserId),
    CONSTRAINT CK_KB_Staff_ColourKey CHECK (ColourKey IN ('blue', 'teal', 'green', 'amber', 'red', 'purple', 'pink', 'slate'))
);
GO
CREATE UNIQUE INDEX UQ_KB_Staff_TenantUser ON dbo.KB_Staff (TenantId, UserId) WHERE UserId IS NOT NULL;
GO

-- Weekly working hours and recurring breaks, local to the location (or the business when LocationId is null).
CREATE TABLE dbo.KB_StaffAvailability
(
    TenantId             INT          NOT NULL,
    StaffAvailabilityId  BIGINT       IDENTITY (1, 1) NOT NULL,
    StaffId              INT          NOT NULL,
    LocationId           INT          NULL,
    DayOfWeek            TINYINT      NOT NULL,
    StartLocal           TIME (0)     NOT NULL,
    EndLocal             TIME (0)     NOT NULL,
    Kind                 VARCHAR (10) NOT NULL,
    CONSTRAINT PK_KB_StaffAvailability PRIMARY KEY CLUSTERED (TenantId, StaffAvailabilityId),
    CONSTRAINT FK_KB_StaffAvailability_Staff FOREIGN KEY (TenantId, StaffId) REFERENCES dbo.KB_Staff (TenantId, StaffId),
    CONSTRAINT FK_KB_StaffAvailability_Location FOREIGN KEY (TenantId, LocationId) REFERENCES dbo.KB_Locations (TenantId, LocationId),
    CONSTRAINT CK_KB_StaffAvailability_Day CHECK (DayOfWeek BETWEEN 1 AND 7),
    CONSTRAINT CK_KB_StaffAvailability_Range CHECK (EndLocal > StartLocal),
    CONSTRAINT CK_KB_StaffAvailability_Kind CHECK (Kind IN ('Working', 'Break'))
);
GO

-- Holidays, time off and sickness, as UTC instants (converted from the business's time zone by the application).
CREATE TABLE dbo.KB_StaffTimeOff
(
    TenantId         INT             NOT NULL,
    StaffTimeOffId   BIGINT          IDENTITY (1, 1) NOT NULL,
    StaffId          INT             NOT NULL,
    StartUtc         DATETIME2 (0)   NOT NULL,
    EndUtc           DATETIME2 (0)   NOT NULL,
    Kind             VARCHAR (10)    NOT NULL,
    Note             NVARCHAR (200)  NULL,
    CreatedUtc       DATETIME2 (0)   NOT NULL CONSTRAINT DF_KB_StaffTimeOff_CreatedUtc DEFAULT SYSUTCDATETIME(),
    CreatedByUserId  BIGINT          NOT NULL,
    CONSTRAINT PK_KB_StaffTimeOff PRIMARY KEY CLUSTERED (TenantId, StaffTimeOffId),
    CONSTRAINT FK_KB_StaffTimeOff_Staff FOREIGN KEY (TenantId, StaffId) REFERENCES dbo.KB_Staff (TenantId, StaffId),
    CONSTRAINT CK_KB_StaffTimeOff_Range CHECK (EndUtc > StartUtc),
    CONSTRAINT CK_KB_StaffTimeOff_Kind CHECK (Kind IN ('Holiday', 'TimeOff', 'Sickness', 'Other'))
);
GO
CREATE INDEX IX_KB_StaffTimeOff_Staff_Start ON dbo.KB_StaffTimeOff (TenantId, StaffId, StartUtc) INCLUDE (EndUtc);
GO

CREATE TABLE dbo.KB_StaffLocations
(
    TenantId    INT  NOT NULL,
    StaffId     INT  NOT NULL,
    LocationId  INT  NOT NULL,
    CONSTRAINT PK_KB_StaffLocations PRIMARY KEY CLUSTERED (TenantId, StaffId, LocationId),
    CONSTRAINT FK_KB_StaffLocations_Staff FOREIGN KEY (TenantId, StaffId) REFERENCES dbo.KB_Staff (TenantId, StaffId),
    CONSTRAINT FK_KB_StaffLocations_Location FOREIGN KEY (TenantId, LocationId) REFERENCES dbo.KB_Locations (TenantId, LocationId)
);
GO

-- Resources -----------------------------------------------------------------------------------------
-- TypeKey is a template resource type (named by terminology Term.ResourceType.<Key>) or the business's own (Name set).
CREATE TABLE dbo.KB_ResourceTypes
(
    TenantId         INT             NOT NULL,
    ResourceTypeId   INT             IDENTITY (1, 1) NOT NULL,
    TypeKey          VARCHAR (50)    NOT NULL,
    Name             NVARCHAR (100)  NULL,
    IsPooled         BIT             NOT NULL,
    DefaultCapacity  SMALLINT        NOT NULL,
    SortOrder        SMALLINT        NOT NULL CONSTRAINT DF_KB_ResourceTypes_SortOrder DEFAULT 0,
    IsActive         BIT             NOT NULL CONSTRAINT DF_KB_ResourceTypes_IsActive DEFAULT 1,
    CONSTRAINT PK_KB_ResourceTypes PRIMARY KEY CLUSTERED (TenantId, ResourceTypeId),
    CONSTRAINT UQ_KB_ResourceTypes_Key UNIQUE (TenantId, TypeKey),
    CONSTRAINT FK_KB_ResourceTypes_Tenant FOREIGN KEY (TenantId) REFERENCES dbo.KB_Tenants (TenantId),
    CONSTRAINT CK_KB_ResourceTypes_Capacity CHECK (DefaultCapacity BETWEEN 1 AND 1000)
);
GO

-- The resource row is the capacity lock target for resources in the booking engine (Phase 4).
CREATE TABLE dbo.KB_Resources
(
    TenantId          INT               NOT NULL,
    ResourceId        INT               IDENTITY (1, 1) NOT NULL,
    PublicId          UNIQUEIDENTIFIER  NOT NULL CONSTRAINT DF_KB_Resources_PublicId DEFAULT NEWSEQUENTIALID(),
    ResourceTypeId    INT               NOT NULL,
    LocationId        INT               NULL,
    Name              NVARCHAR (200)    NOT NULL,
    Capacity          SMALLINT          NOT NULL,
    ColourKey         VARCHAR (20)      NOT NULL CONSTRAINT DF_KB_Resources_ColourKey DEFAULT 'teal',
    IsBookable        BIT               NOT NULL CONSTRAINT DF_KB_Resources_IsBookable DEFAULT 1,
    IsActive          BIT               NOT NULL CONSTRAINT DF_KB_Resources_IsActive DEFAULT 1,
    SortOrder         SMALLINT          NOT NULL CONSTRAINT DF_KB_Resources_SortOrder DEFAULT 0,
    CreatedUtc        DATETIME2 (0)     NOT NULL CONSTRAINT DF_KB_Resources_CreatedUtc DEFAULT SYSUTCDATETIME(),
    CreatedByUserId   BIGINT            NOT NULL,
    ModifiedUtc       DATETIME2 (0)     NULL,
    ModifiedByUserId  BIGINT            NULL,
    RowVersion        ROWVERSION        NOT NULL,
    CONSTRAINT PK_KB_Resources PRIMARY KEY CLUSTERED (TenantId, ResourceId),
    CONSTRAINT UQ_KB_Resources_PublicId UNIQUE (PublicId),
    CONSTRAINT FK_KB_Resources_Type FOREIGN KEY (TenantId, ResourceTypeId) REFERENCES dbo.KB_ResourceTypes (TenantId, ResourceTypeId),
    CONSTRAINT FK_KB_Resources_Location FOREIGN KEY (TenantId, LocationId) REFERENCES dbo.KB_Locations (TenantId, LocationId),
    CONSTRAINT CK_KB_Resources_Capacity CHECK (Capacity BETWEEN 1 AND 1000),
    CONSTRAINT CK_KB_Resources_ColourKey CHECK (ColourKey IN ('blue', 'teal', 'green', 'amber', 'red', 'purple', 'pink', 'slate'))
);
GO

-- Optional weekly availability; a resource without rows follows its location's opening hours.
CREATE TABLE dbo.KB_ResourceAvailability
(
    TenantId                INT       NOT NULL,
    ResourceAvailabilityId  BIGINT    IDENTITY (1, 1) NOT NULL,
    ResourceId              INT       NOT NULL,
    DayOfWeek               TINYINT   NOT NULL,
    StartLocal              TIME (0)  NOT NULL,
    EndLocal                TIME (0)  NOT NULL,
    CONSTRAINT PK_KB_ResourceAvailability PRIMARY KEY CLUSTERED (TenantId, ResourceAvailabilityId),
    CONSTRAINT FK_KB_ResourceAvailability_Resource FOREIGN KEY (TenantId, ResourceId) REFERENCES dbo.KB_Resources (TenantId, ResourceId),
    CONSTRAINT CK_KB_ResourceAvailability_Day CHECK (DayOfWeek BETWEEN 1 AND 7),
    CONSTRAINT CK_KB_ResourceAvailability_Range CHECK (EndLocal > StartLocal)
);
GO

CREATE TABLE dbo.KB_ResourceClosures
(
    TenantId           INT             NOT NULL,
    ResourceClosureId  BIGINT          IDENTITY (1, 1) NOT NULL,
    ResourceId         INT             NOT NULL,
    StartUtc           DATETIME2 (0)   NOT NULL,
    EndUtc             DATETIME2 (0)   NOT NULL,
    Reason             NVARCHAR (200)  NULL,
    CreatedUtc         DATETIME2 (0)   NOT NULL CONSTRAINT DF_KB_ResourceClosures_CreatedUtc DEFAULT SYSUTCDATETIME(),
    CreatedByUserId    BIGINT          NOT NULL,
    CONSTRAINT PK_KB_ResourceClosures PRIMARY KEY CLUSTERED (TenantId, ResourceClosureId),
    CONSTRAINT FK_KB_ResourceClosures_Resource FOREIGN KEY (TenantId, ResourceId) REFERENCES dbo.KB_Resources (TenantId, ResourceId),
    CONSTRAINT CK_KB_ResourceClosures_Range CHECK (EndUtc > StartUtc)
);
GO

-- Services ------------------------------------------------------------------------------------------
CREATE TABLE dbo.KB_ServiceCategories
(
    TenantId           INT             NOT NULL,
    ServiceCategoryId  INT             IDENTITY (1, 1) NOT NULL,
    Name               NVARCHAR (100)  NOT NULL,
    SortOrder          SMALLINT        NOT NULL CONSTRAINT DF_KB_ServiceCategories_SortOrder DEFAULT 0,
    CONSTRAINT PK_KB_ServiceCategories PRIMARY KEY CLUSTERED (TenantId, ServiceCategoryId),
    CONSTRAINT UQ_KB_ServiceCategories_Name UNIQUE (TenantId, Name),
    CONSTRAINT FK_KB_ServiceCategories_Tenant FOREIGN KEY (TenantId) REFERENCES dbo.KB_Tenants (TenantId)
);
GO

CREATE TABLE dbo.KB_Services
(
    TenantId             INT               NOT NULL,
    ServiceId            INT               IDENTITY (1, 1) NOT NULL,
    PublicId             UNIQUEIDENTIFIER  NOT NULL CONSTRAINT DF_KB_Services_PublicId DEFAULT NEWSEQUENTIALID(),
    ServiceCategoryId    INT               NULL,
    Name                 NVARCHAR (200)    NOT NULL,
    Description          NVARCHAR (2000)   NULL,
    DurationMinutes      SMALLINT          NOT NULL,
    PricingMode          VARCHAR (10)      NOT NULL,
    PriceAmount          DECIMAL (19, 4)   NULL,
    CurrencyCode         CHAR (3)          NOT NULL,
    PreparationMinutes   SMALLINT          NOT NULL CONSTRAINT DF_KB_Services_Preparation DEFAULT 0,
    CleanupMinutes       SMALLINT          NOT NULL CONSTRAINT DF_KB_Services_Cleanup DEFAULT 0,
    Capacity             SMALLINT          NOT NULL CONSTRAINT DF_KB_Services_Capacity DEFAULT 1,
    ColourKey            VARCHAR (20)      NOT NULL CONSTRAINT DF_KB_Services_ColourKey DEFAULT 'blue',
    IsOnlineBookable     BIT               NOT NULL CONSTRAINT DF_KB_Services_IsOnlineBookable DEFAULT 1,
    IsActive             BIT               NOT NULL CONSTRAINT DF_KB_Services_IsActive DEFAULT 1,
    SortOrder            SMALLINT          NOT NULL CONSTRAINT DF_KB_Services_SortOrder DEFAULT 0,
    SourceServiceKey     VARCHAR (50)      NULL,
    CreatedUtc           DATETIME2 (0)     NOT NULL CONSTRAINT DF_KB_Services_CreatedUtc DEFAULT SYSUTCDATETIME(),
    CreatedByUserId      BIGINT            NOT NULL,
    ModifiedUtc          DATETIME2 (0)     NULL,
    ModifiedByUserId     BIGINT            NULL,
    RowVersion           ROWVERSION        NOT NULL,
    CONSTRAINT PK_KB_Services PRIMARY KEY CLUSTERED (TenantId, ServiceId),
    CONSTRAINT UQ_KB_Services_PublicId UNIQUE (PublicId),
    CONSTRAINT FK_KB_Services_Tenant FOREIGN KEY (TenantId) REFERENCES dbo.KB_Tenants (TenantId),
    CONSTRAINT FK_KB_Services_Category FOREIGN KEY (TenantId, ServiceCategoryId) REFERENCES dbo.KB_ServiceCategories (TenantId, ServiceCategoryId),
    CONSTRAINT CK_KB_Services_Duration CHECK (DurationMinutes BETWEEN 5 AND 1440),
    CONSTRAINT CK_KB_Services_PricingMode CHECK (PricingMode IN ('Fixed', 'PerHour', 'Free')),
    CONSTRAINT CK_KB_Services_Price CHECK ((PricingMode = 'Free' AND PriceAmount IS NULL) OR (PricingMode <> 'Free' AND PriceAmount >= 0)),
    CONSTRAINT CK_KB_Services_Buffers CHECK (PreparationMinutes BETWEEN 0 AND 240 AND CleanupMinutes BETWEEN 0 AND 240),
    CONSTRAINT CK_KB_Services_Capacity CHECK (Capacity BETWEEN 1 AND 1000),
    CONSTRAINT CK_KB_Services_ColourKey CHECK (ColourKey IN ('blue', 'teal', 'green', 'amber', 'red', 'purple', 'pink', 'slate'))
);
GO

-- What a booking of the service needs: staff, or a number of resources of a type (generic requirement model).
CREATE TABLE dbo.KB_ServiceRequirements
(
    TenantId              INT           NOT NULL,
    ServiceRequirementId  BIGINT        IDENTITY (1, 1) NOT NULL,
    ServiceId             INT           NOT NULL,
    Ordinal               TINYINT       NOT NULL,
    Kind                  VARCHAR (10)  NOT NULL,
    ResourceTypeId        INT           NULL,
    Quantity              TINYINT       NOT NULL,
    CONSTRAINT PK_KB_ServiceRequirements PRIMARY KEY CLUSTERED (TenantId, ServiceRequirementId),
    CONSTRAINT UQ_KB_ServiceRequirements_Ordinal UNIQUE (TenantId, ServiceId, Ordinal),
    CONSTRAINT FK_KB_ServiceRequirements_Service FOREIGN KEY (TenantId, ServiceId) REFERENCES dbo.KB_Services (TenantId, ServiceId),
    CONSTRAINT FK_KB_ServiceRequirements_Type FOREIGN KEY (TenantId, ResourceTypeId) REFERENCES dbo.KB_ResourceTypes (TenantId, ResourceTypeId),
    CONSTRAINT CK_KB_ServiceRequirements_Kind CHECK ((Kind = 'Staff' AND ResourceTypeId IS NULL) OR (Kind = 'Resource' AND ResourceTypeId IS NOT NULL)),
    CONSTRAINT CK_KB_ServiceRequirements_Quantity CHECK (Quantity BETWEEN 1 AND 20)
);
GO

-- Which staff provide which services (spec's KB_StaffServices and KB_ServiceStaff are one relationship).
CREATE TABLE dbo.KB_StaffServices
(
    TenantId   INT  NOT NULL,
    StaffId    INT  NOT NULL,
    ServiceId  INT  NOT NULL,
    CONSTRAINT PK_KB_StaffServices PRIMARY KEY CLUSTERED (TenantId, StaffId, ServiceId),
    CONSTRAINT FK_KB_StaffServices_Staff FOREIGN KEY (TenantId, StaffId) REFERENCES dbo.KB_Staff (TenantId, StaffId),
    CONSTRAINT FK_KB_StaffServices_Service FOREIGN KEY (TenantId, ServiceId) REFERENCES dbo.KB_Services (TenantId, ServiceId)
);
GO
CREATE INDEX IX_KB_StaffServices_Service ON dbo.KB_StaffServices (TenantId, ServiceId, StaffId);
GO

-- Customers -----------------------------------------------------------------------------------------
-- Communication preferences are columns here (one row per customer), not a separate table.
CREATE TABLE dbo.KB_Customers
(
    TenantId              INT               NOT NULL,
    CustomerId            BIGINT            IDENTITY (1, 1) NOT NULL,
    PublicId              UNIQUEIDENTIFIER  NOT NULL CONSTRAINT DF_KB_Customers_PublicId DEFAULT NEWSEQUENTIALID(),
    DisplayName           NVARCHAR (200)    NOT NULL,
    GivenName             NVARCHAR (100)    NULL,
    FamilyName            NVARCHAR (100)    NULL,
    Email                 NVARCHAR (256)    NULL,
    Phone                 NVARCHAR (40)     NULL,
    PreferredCulture      VARCHAR (10)      NULL,
    AddressId             BIGINT            NULL,
    SmsReminders          BIT               NOT NULL CONSTRAINT DF_KB_Customers_SmsReminders DEFAULT 1,
    EmailReminders        BIT               NOT NULL CONSTRAINT DF_KB_Customers_EmailReminders DEFAULT 1,
    PreferencesUpdatedUtc DATETIME2 (0)     NULL,
    IsArchived            BIT               NOT NULL CONSTRAINT DF_KB_Customers_IsArchived DEFAULT 0,
    ArchivedUtc           DATETIME2 (0)     NULL,
    CreatedUtc            DATETIME2 (0)     NOT NULL CONSTRAINT DF_KB_Customers_CreatedUtc DEFAULT SYSUTCDATETIME(),
    CreatedByUserId       BIGINT            NULL,
    ModifiedUtc           DATETIME2 (0)     NULL,
    ModifiedByUserId      BIGINT            NULL,
    RowVersion            ROWVERSION        NOT NULL,
    CONSTRAINT PK_KB_Customers PRIMARY KEY CLUSTERED (TenantId, CustomerId),
    CONSTRAINT UQ_KB_Customers_PublicId UNIQUE (PublicId),
    CONSTRAINT FK_KB_Customers_Tenant FOREIGN KEY (TenantId) REFERENCES dbo.KB_Tenants (TenantId),
    CONSTRAINT FK_KB_Customers_Address FOREIGN KEY (TenantId, AddressId) REFERENCES dbo.KB_Addresses (TenantId, AddressId)
);
GO
CREATE INDEX IX_KB_Customers_Tenant_Name ON dbo.KB_Customers (TenantId, IsArchived, DisplayName);
CREATE INDEX IX_KB_Customers_Tenant_Email ON dbo.KB_Customers (TenantId, Email) WHERE Email IS NOT NULL;
CREATE INDEX IX_KB_Customers_Tenant_Phone ON dbo.KB_Customers (TenantId, Phone) WHERE Phone IS NOT NULL;
GO

CREATE TABLE dbo.KB_CustomerContacts
(
    TenantId           INT             NOT NULL,
    CustomerContactId  BIGINT          IDENTITY (1, 1) NOT NULL,
    CustomerId         BIGINT          NOT NULL,
    Kind               VARCHAR (10)    NOT NULL,
    Label              NVARCHAR (100)  NULL,
    Value              NVARCHAR (256)  NOT NULL,
    CONSTRAINT PK_KB_CustomerContacts PRIMARY KEY CLUSTERED (TenantId, CustomerContactId),
    CONSTRAINT FK_KB_CustomerContacts_Customer FOREIGN KEY (TenantId, CustomerId) REFERENCES dbo.KB_Customers (TenantId, CustomerId),
    CONSTRAINT CK_KB_CustomerContacts_Kind CHECK (Kind IN ('Email', 'Phone', 'Mobile'))
);
GO

CREATE TABLE dbo.KB_CustomerNotes
(
    TenantId         INT              NOT NULL,
    CustomerNoteId   BIGINT           IDENTITY (1, 1) NOT NULL,
    CustomerId       BIGINT           NOT NULL,
    Body             NVARCHAR (4000)  NOT NULL,
    IsConfidential   BIT              NOT NULL,
    CreatedUtc       DATETIME2 (0)    NOT NULL CONSTRAINT DF_KB_CustomerNotes_CreatedUtc DEFAULT SYSUTCDATETIME(),
    CreatedByUserId  BIGINT           NOT NULL,
    CONSTRAINT PK_KB_CustomerNotes PRIMARY KEY CLUSTERED (TenantId, CustomerNoteId),
    CONSTRAINT FK_KB_CustomerNotes_Customer FOREIGN KEY (TenantId, CustomerId) REFERENCES dbo.KB_Customers (TenantId, CustomerId),
    CONSTRAINT FK_KB_CustomerNotes_User FOREIGN KEY (CreatedByUserId) REFERENCES dbo.KB_Users (UserId)
);
GO

-- The pet, vehicle, property or student a service is for. The type key comes from the template's
-- ServiceRecipients capability; its name from terminology (Term.Recipient).
CREATE TABLE dbo.KB_ServiceRecipients
(
    TenantId            INT               NOT NULL,
    ServiceRecipientId  BIGINT            IDENTITY (1, 1) NOT NULL,
    PublicId            UNIQUEIDENTIFIER  NOT NULL CONSTRAINT DF_KB_ServiceRecipients_PublicId DEFAULT NEWSEQUENTIALID(),
    CustomerId          BIGINT            NOT NULL,
    RecipientTypeKey    VARCHAR (50)      NOT NULL,
    DisplayName         NVARCHAR (200)    NOT NULL,
    IsArchived          BIT               NOT NULL CONSTRAINT DF_KB_ServiceRecipients_IsArchived DEFAULT 0,
    CreatedUtc          DATETIME2 (0)     NOT NULL CONSTRAINT DF_KB_ServiceRecipients_CreatedUtc DEFAULT SYSUTCDATETIME(),
    CreatedByUserId     BIGINT            NOT NULL,
    RowVersion          ROWVERSION        NOT NULL,
    CONSTRAINT PK_KB_ServiceRecipients PRIMARY KEY CLUSTERED (TenantId, ServiceRecipientId),
    CONSTRAINT UQ_KB_ServiceRecipients_PublicId UNIQUE (PublicId),
    CONSTRAINT FK_KB_ServiceRecipients_Customer FOREIGN KEY (TenantId, CustomerId) REFERENCES dbo.KB_Customers (TenantId, CustomerId)
);
GO
CREATE INDEX IX_KB_ServiceRecipients_Customer ON dbo.KB_ServiceRecipients (TenantId, CustomerId);
GO

-- Table types ---------------------------------------------------------------------------------------
-- One weekly interval. Kind is 'Working' or 'Break' for staff; ignored elsewhere.
CREATE TYPE dbo.KB_TT_WeeklyInterval AS TABLE
(
    DayOfWeek   TINYINT      NOT NULL,
    StartLocal  TIME (0)     NOT NULL,
    EndLocal    TIME (0)     NOT NULL,
    Kind        VARCHAR (10) NOT NULL,
    PRIMARY KEY (DayOfWeek, Kind, StartLocal)
);
GO

CREATE TYPE dbo.KB_TT_ServiceRequirement AS TABLE
(
    Ordinal         TINYINT      NOT NULL PRIMARY KEY,
    Kind            VARCHAR (10) NOT NULL,
    ResourceTypeId  INT          NULL,
    Quantity        TINYINT      NOT NULL
);
GO

-- Record history for one entity (KB_SP_Customer_History).
CREATE INDEX IX_KB_AuditLogs_Tenant_Entity ON dbo.KB_AuditLogs (TenantId, EntityType, EntityId, CreatedUtc);
GO
