/*
0006: Advanced booking (Phase 6). Schedule periods (terms), recurrence rules and their exceptions, links between
appointments, waiting lists, session packages, service areas for mobile staff, and resource combinations.
Appointments gain the recurrence rule they belong to and the local date of their place in the series; attendees
gain the customer package that paid for their place. See docs/DATABASE.md §4.8 (added in Phase 6) and
docs/ARCHITECTURE.md §7.9. Every table is tenant-owned and every relationship is a composite foreign key that
includes TenantId.
Recovery: new tables only, plus nullable columns on KB_Appointments and KB_AppointmentAttendees.
*/

-- Schedule periods ----------------------------------------------------------------------------------
-- Named date ranges (a school term, a season, a course) in the business's local dates. A recurring series can be
-- tied to one, and then only produces occurrences inside it.
CREATE TABLE dbo.KB_SchedulePeriods
(
    TenantId          INT             NOT NULL,
    SchedulePeriodId  INT             IDENTITY (1, 1) NOT NULL,
    Name              NVARCHAR (100)  NOT NULL,
    Kind              VARCHAR (10)    NOT NULL,
    StartLocalDate    DATE            NOT NULL,
    EndLocalDate      DATE            NOT NULL,
    IsActive          BIT             NOT NULL CONSTRAINT DF_KB_SchedulePeriods_IsActive DEFAULT 1,
    CreatedUtc        DATETIME2 (0)   NOT NULL CONSTRAINT DF_KB_SchedulePeriods_CreatedUtc DEFAULT SYSUTCDATETIME(),
    RowVersion        ROWVERSION      NOT NULL,
    CONSTRAINT PK_KB_SchedulePeriods PRIMARY KEY CLUSTERED (TenantId, SchedulePeriodId),
    CONSTRAINT FK_KB_SchedulePeriods_Tenant FOREIGN KEY (TenantId) REFERENCES dbo.KB_Tenants (TenantId),
    CONSTRAINT CK_KB_SchedulePeriods_Kind CHECK (Kind IN ('Term', 'Season', 'Course')),
    CONSTRAINT CK_KB_SchedulePeriods_Dates CHECK (EndLocalDate >= StartLocalDate AND DATEDIFF (DAY, StartLocalDate, EndLocalDate) <= 731)
);
GO

-- Recurrence ----------------------------------------------------------------------------------------
-- A rule in local wall-clock time (ARCHITECTURE §7.9). Occurrences are ordinary appointments, created up to a
-- rolling horizon; TemplateAppointmentId is the occurrence the next ones are copied from.
CREATE TABLE dbo.KB_AppointmentRecurrenceRules
(
    TenantId                    INT            NOT NULL,
    RecurrenceRuleId            BIGINT         IDENTITY (1, 1) NOT NULL,
    Frequency                   VARCHAR (12)   NOT NULL,
    Interval                    SMALLINT       NOT NULL,
    WeekdayMask                 TINYINT        NULL,
    DayOfMonth                  TINYINT        NULL,
    StartLocalDate              DATE           NOT NULL,
    StartLocalTime              TIME (0)       NOT NULL,
    TimeZoneId                  VARCHAR (64)   NOT NULL,
    EndLocalDate                DATE           NULL,
    OccurrenceCount             SMALLINT       NOT NULL,
    SchedulePeriodId            INT            NULL,
    HorizonWeeks                SMALLINT       NOT NULL,
    MaterialisedUntilLocalDate  DATE           NOT NULL,
    TemplateAppointmentId       BIGINT         NOT NULL,
    ParentRecurrenceRuleId      BIGINT         NULL,
    IsActive                    BIT            NOT NULL CONSTRAINT DF_KB_AppointmentRecurrenceRules_IsActive DEFAULT 1,
    CreatedUtc                  DATETIME2 (0)  NOT NULL CONSTRAINT DF_KB_AppointmentRecurrenceRules_CreatedUtc DEFAULT SYSUTCDATETIME(),
    CreatedByUserId             BIGINT         NULL,
    RowVersion                  ROWVERSION     NOT NULL,
    CONSTRAINT PK_KB_AppointmentRecurrenceRules PRIMARY KEY CLUSTERED (TenantId, RecurrenceRuleId),
    CONSTRAINT FK_KB_AppointmentRecurrenceRules_Tenant FOREIGN KEY (TenantId) REFERENCES dbo.KB_Tenants (TenantId),
    CONSTRAINT FK_KB_AppointmentRecurrenceRules_Template FOREIGN KEY (TenantId, TemplateAppointmentId) REFERENCES dbo.KB_Appointments (TenantId, AppointmentId),
    CONSTRAINT FK_KB_AppointmentRecurrenceRules_Period FOREIGN KEY (TenantId, SchedulePeriodId) REFERENCES dbo.KB_SchedulePeriods (TenantId, SchedulePeriodId),
    CONSTRAINT FK_KB_AppointmentRecurrenceRules_Parent FOREIGN KEY (TenantId, ParentRecurrenceRuleId) REFERENCES dbo.KB_AppointmentRecurrenceRules (TenantId, RecurrenceRuleId),
    CONSTRAINT CK_KB_AppointmentRecurrenceRules_Frequency CHECK (Frequency IN ('Daily', 'Weekly', 'Fortnightly', 'Monthly')),
    CONSTRAINT CK_KB_AppointmentRecurrenceRules_Interval CHECK (Interval BETWEEN 1 AND 52),
    CONSTRAINT CK_KB_AppointmentRecurrenceRules_Weekdays CHECK (WeekdayMask IS NULL OR WeekdayMask BETWEEN 1 AND 127),
    CONSTRAINT CK_KB_AppointmentRecurrenceRules_DayOfMonth CHECK (DayOfMonth IS NULL OR DayOfMonth BETWEEN 1 AND 31),
    CONSTRAINT CK_KB_AppointmentRecurrenceRules_End CHECK (EndLocalDate IS NULL OR EndLocalDate >= StartLocalDate),
    CONSTRAINT CK_KB_AppointmentRecurrenceRules_Count CHECK (OccurrenceCount BETWEEN 1 AND 520),
    CONSTRAINT CK_KB_AppointmentRecurrenceRules_Horizon CHECK (HorizonWeeks BETWEEN 1 AND 104)
);
GO
CREATE INDEX IX_KB_AppointmentRecurrenceRules_Due ON dbo.KB_AppointmentRecurrenceRules (MaterialisedUntilLocalDate) INCLUDE (HorizonWeeks) WHERE IsActive = 1;
GO

ALTER TABLE dbo.KB_Appointments ADD
    RecurrenceRuleId     BIGINT  NULL,
    OccurrenceLocalDate  DATE    NULL;
GO
ALTER TABLE dbo.KB_Appointments ADD
    CONSTRAINT FK_KB_Appointments_RecurrenceRule FOREIGN KEY (TenantId, RecurrenceRuleId) REFERENCES dbo.KB_AppointmentRecurrenceRules (TenantId, RecurrenceRuleId),
    CONSTRAINT CK_KB_Appointments_Occurrence CHECK ((RecurrenceRuleId IS NULL AND OccurrenceLocalDate IS NULL) OR (RecurrenceRuleId IS NOT NULL AND OccurrenceLocalDate IS NOT NULL));
GO
-- One appointment per date of a series, so two horizon runs can never create the same occurrence twice.
CREATE UNIQUE INDEX UX_KB_Appointments_Occurrence ON dbo.KB_Appointments (TenantId, RecurrenceRuleId, OccurrenceLocalDate) WHERE RecurrenceRuleId IS NOT NULL;
GO

-- A date of a series that has no appointment on purpose (Skipped, Cancelled) or because it could not be booked
-- (Conflict, with the reason). The horizon job never fills a date that has an exception.
CREATE TABLE dbo.KB_AppointmentRecurrenceExceptions
(
    TenantId                 INT             NOT NULL,
    RecurrenceExceptionId    BIGINT          IDENTITY (1, 1) NOT NULL,
    RecurrenceRuleId         BIGINT          NOT NULL,
    OriginalLocalDate        DATE            NOT NULL,
    Kind                     VARCHAR (10)    NOT NULL,
    ReasonCode               VARCHAR (100)   NULL,
    CreatedUtc               DATETIME2 (0)   NOT NULL CONSTRAINT DF_KB_AppointmentRecurrenceExceptions_CreatedUtc DEFAULT SYSUTCDATETIME(),
    CONSTRAINT PK_KB_AppointmentRecurrenceExceptions PRIMARY KEY CLUSTERED (TenantId, RecurrenceExceptionId),
    CONSTRAINT UQ_KB_AppointmentRecurrenceExceptions_Date UNIQUE (TenantId, RecurrenceRuleId, OriginalLocalDate),
    CONSTRAINT FK_KB_AppointmentRecurrenceExceptions_Rule FOREIGN KEY (TenantId, RecurrenceRuleId) REFERENCES dbo.KB_AppointmentRecurrenceRules (TenantId, RecurrenceRuleId),
    CONSTRAINT CK_KB_AppointmentRecurrenceExceptions_Kind CHECK (Kind IN ('Skipped', 'Cancelled', 'Conflict'))
);
GO

-- Linked appointments -------------------------------------------------------------------------------
CREATE TABLE dbo.KB_AppointmentLinks
(
    TenantId           INT            NOT NULL,
    AppointmentLinkId  BIGINT         IDENTITY (1, 1) NOT NULL,
    FromAppointmentId  BIGINT         NOT NULL,
    ToAppointmentId    BIGINT         NOT NULL,
    LinkKind           VARCHAR (12)   NOT NULL,
    CreatedUtc         DATETIME2 (0)  NOT NULL CONSTRAINT DF_KB_AppointmentLinks_CreatedUtc DEFAULT SYSUTCDATETIME(),
    CreatedByUserId    BIGINT         NULL,
    CONSTRAINT PK_KB_AppointmentLinks PRIMARY KEY CLUSTERED (TenantId, AppointmentLinkId),
    CONSTRAINT UQ_KB_AppointmentLinks_Pair UNIQUE (TenantId, FromAppointmentId, ToAppointmentId),
    CONSTRAINT FK_KB_AppointmentLinks_From FOREIGN KEY (TenantId, FromAppointmentId) REFERENCES dbo.KB_Appointments (TenantId, AppointmentId),
    CONSTRAINT FK_KB_AppointmentLinks_To FOREIGN KEY (TenantId, ToAppointmentId) REFERENCES dbo.KB_Appointments (TenantId, AppointmentId),
    CONSTRAINT CK_KB_AppointmentLinks_Kind CHECK (LinkKind IN ('FollowUp', 'Collection')),
    CONSTRAINT CK_KB_AppointmentLinks_Distinct CHECK (FromAppointmentId <> ToAppointmentId)
);
GO
CREATE INDEX IX_KB_AppointmentLinks_To ON dbo.KB_AppointmentLinks (TenantId, ToAppointmentId);
GO

-- Waiting lists -------------------------------------------------------------------------------------
-- An entry waits either for places on one session (AppointmentId) or for a service in a time window (ServiceId).
-- Offers are made in the order customers joined.
CREATE TABLE dbo.KB_WaitingListEntries
(
    TenantId              INT             NOT NULL,
    WaitingListEntryId    BIGINT          IDENTITY (1, 1) NOT NULL,
    AppointmentId         BIGINT          NULL,
    ServiceId             INT             NULL,
    CustomerId            BIGINT          NOT NULL,
    Places                SMALLINT        NOT NULL CONSTRAINT DF_KB_WaitingListEntries_Places DEFAULT 1,
    PreferredFromUtc      DATETIME2 (0)   NULL,
    PreferredToUtc        DATETIME2 (0)   NULL,
    Status                VARCHAR (10)    NOT NULL CONSTRAINT DF_KB_WaitingListEntries_Status DEFAULT 'Waiting',
    Notes                 NVARCHAR (500)  NULL,
    CreatedUtc            DATETIME2 (3)   NOT NULL CONSTRAINT DF_KB_WaitingListEntries_CreatedUtc DEFAULT SYSUTCDATETIME(),
    CreatedByUserId       BIGINT          NULL,
    OfferedUtc            DATETIME2 (0)   NULL,
    OfferExpiresUtc       DATETIME2 (0)   NULL,
    OfferedAppointmentId  BIGINT          NULL,
    OfferedStartUtc       DATETIME2 (0)   NULL,
    ResultAppointmentId   BIGINT          NULL,
    ClosedUtc             DATETIME2 (0)   NULL,
    RowVersion            ROWVERSION      NOT NULL,
    CONSTRAINT PK_KB_WaitingListEntries PRIMARY KEY CLUSTERED (TenantId, WaitingListEntryId),
    CONSTRAINT FK_KB_WaitingListEntries_Appointment FOREIGN KEY (TenantId, AppointmentId) REFERENCES dbo.KB_Appointments (TenantId, AppointmentId),
    CONSTRAINT FK_KB_WaitingListEntries_Service FOREIGN KEY (TenantId, ServiceId) REFERENCES dbo.KB_Services (TenantId, ServiceId),
    CONSTRAINT FK_KB_WaitingListEntries_Customer FOREIGN KEY (TenantId, CustomerId) REFERENCES dbo.KB_Customers (TenantId, CustomerId),
    CONSTRAINT FK_KB_WaitingListEntries_Offered FOREIGN KEY (TenantId, OfferedAppointmentId) REFERENCES dbo.KB_Appointments (TenantId, AppointmentId),
    CONSTRAINT FK_KB_WaitingListEntries_Result FOREIGN KEY (TenantId, ResultAppointmentId) REFERENCES dbo.KB_Appointments (TenantId, AppointmentId),
    CONSTRAINT CK_KB_WaitingListEntries_Target CHECK ((AppointmentId IS NULL AND ServiceId IS NOT NULL) OR (AppointmentId IS NOT NULL AND ServiceId IS NULL)),
    CONSTRAINT CK_KB_WaitingListEntries_Places CHECK (Places BETWEEN 1 AND 1000),
    CONSTRAINT CK_KB_WaitingListEntries_Window CHECK (PreferredFromUtc IS NULL OR PreferredToUtc IS NULL OR PreferredToUtc > PreferredFromUtc),
    CONSTRAINT CK_KB_WaitingListEntries_Status CHECK (Status IN ('Waiting', 'Offered', 'Accepted', 'Declined', 'Expired', 'Removed')),
    CONSTRAINT CK_KB_WaitingListEntries_Offer CHECK ((Status = 'Offered' AND OfferExpiresUtc IS NOT NULL) OR Status <> 'Offered')
);
GO
CREATE INDEX IX_KB_WaitingListEntries_Appointment ON dbo.KB_WaitingListEntries (TenantId, AppointmentId, Status) WHERE AppointmentId IS NOT NULL;
CREATE INDEX IX_KB_WaitingListEntries_Service ON dbo.KB_WaitingListEntries (TenantId, ServiceId, Status) WHERE ServiceId IS NOT NULL;
CREATE INDEX IX_KB_WaitingListEntries_Offers ON dbo.KB_WaitingListEntries (OfferExpiresUtc) WHERE Status = 'Offered';
-- A customer waits once for the same session.
CREATE UNIQUE INDEX UX_KB_WaitingListEntries_Open ON dbo.KB_WaitingListEntries (TenantId, AppointmentId, CustomerId)
    WHERE AppointmentId IS NOT NULL AND Status IN ('Waiting', 'Offered');
GO

-- Session packages ----------------------------------------------------------------------------------
CREATE TABLE dbo.KB_ServicePackages
(
    TenantId          INT              NOT NULL,
    ServicePackageId  INT              IDENTITY (1, 1) NOT NULL,
    Name              NVARCHAR (200)   NOT NULL,
    ServiceId         INT              NOT NULL,
    SessionCount      SMALLINT         NOT NULL,
    PriceAmount       DECIMAL (19, 4)  NOT NULL,
    CurrencyCode      CHAR (3)         NOT NULL,
    ValidityDays      SMALLINT         NULL,
    IsActive          BIT              NOT NULL CONSTRAINT DF_KB_ServicePackages_IsActive DEFAULT 1,
    CreatedUtc        DATETIME2 (0)    NOT NULL CONSTRAINT DF_KB_ServicePackages_CreatedUtc DEFAULT SYSUTCDATETIME(),
    RowVersion        ROWVERSION       NOT NULL,
    CONSTRAINT PK_KB_ServicePackages PRIMARY KEY CLUSTERED (TenantId, ServicePackageId),
    CONSTRAINT FK_KB_ServicePackages_Service FOREIGN KEY (TenantId, ServiceId) REFERENCES dbo.KB_Services (TenantId, ServiceId),
    CONSTRAINT CK_KB_ServicePackages_Sessions CHECK (SessionCount BETWEEN 1 AND 1000),
    CONSTRAINT CK_KB_ServicePackages_Price CHECK (PriceAmount >= 0),
    CONSTRAINT CK_KB_ServicePackages_Validity CHECK (ValidityDays IS NULL OR ValidityDays BETWEEN 1 AND 3660)
);
GO

-- A package a customer bought. SessionsUsed only changes inside KB_SP_CustomerPackage_Redeem and _Reverse, which
-- lock the row, so concurrent bookings can never use more sessions than were bought.
CREATE TABLE dbo.KB_CustomerPackages
(
    TenantId           INT              NOT NULL,
    CustomerPackageId  BIGINT           IDENTITY (1, 1) NOT NULL,
    CustomerId         BIGINT           NOT NULL,
    ServicePackageId   INT              NOT NULL,
    ServiceId          INT              NOT NULL,
    Name               NVARCHAR (200)   NOT NULL,
    SessionsTotal      SMALLINT         NOT NULL,
    SessionsUsed       SMALLINT         NOT NULL CONSTRAINT DF_KB_CustomerPackages_Used DEFAULT 0,
    PriceAmount        DECIMAL (19, 4)  NOT NULL,
    CurrencyCode       CHAR (3)         NOT NULL,
    PurchasedUtc       DATETIME2 (0)    NOT NULL CONSTRAINT DF_KB_CustomerPackages_PurchasedUtc DEFAULT SYSUTCDATETIME(),
    ExpiresUtc         DATETIME2 (0)    NULL,
    CancelledUtc       DATETIME2 (0)    NULL,
    SoldByUserId       BIGINT           NULL,
    RowVersion         ROWVERSION       NOT NULL,
    CONSTRAINT PK_KB_CustomerPackages PRIMARY KEY CLUSTERED (TenantId, CustomerPackageId),
    CONSTRAINT FK_KB_CustomerPackages_Customer FOREIGN KEY (TenantId, CustomerId) REFERENCES dbo.KB_Customers (TenantId, CustomerId),
    CONSTRAINT FK_KB_CustomerPackages_Package FOREIGN KEY (TenantId, ServicePackageId) REFERENCES dbo.KB_ServicePackages (TenantId, ServicePackageId),
    CONSTRAINT FK_KB_CustomerPackages_Service FOREIGN KEY (TenantId, ServiceId) REFERENCES dbo.KB_Services (TenantId, ServiceId),
    CONSTRAINT CK_KB_CustomerPackages_Balance CHECK (SessionsUsed BETWEEN 0 AND SessionsTotal),
    CONSTRAINT CK_KB_CustomerPackages_Total CHECK (SessionsTotal BETWEEN 1 AND 1000)
);
GO
CREATE INDEX IX_KB_CustomerPackages_Customer ON dbo.KB_CustomerPackages (TenantId, CustomerId);
GO

ALTER TABLE dbo.KB_AppointmentAttendees ADD CustomerPackageId BIGINT NULL;
GO
ALTER TABLE dbo.KB_AppointmentAttendees ADD
    CONSTRAINT FK_KB_AppointmentAttendees_Package FOREIGN KEY (TenantId, CustomerPackageId) REFERENCES dbo.KB_CustomerPackages (TenantId, CustomerPackageId);
GO
CREATE INDEX IX_KB_AppointmentAttendees_Package ON dbo.KB_AppointmentAttendees (TenantId, CustomerPackageId) WHERE CustomerPackageId IS NOT NULL;
GO

-- Service areas -------------------------------------------------------------------------------------
-- Areas that mobile staff cover, matched on the start of a postal code, with an optional travel time.
CREATE TABLE dbo.KB_ServiceAreas
(
    TenantId        INT             NOT NULL,
    ServiceAreaId   INT             IDENTITY (1, 1) NOT NULL,
    Name            NVARCHAR (100)  NOT NULL,
    TravelMinutes   SMALLINT        NULL,
    IsActive        BIT             NOT NULL CONSTRAINT DF_KB_ServiceAreas_IsActive DEFAULT 1,
    CreatedUtc      DATETIME2 (0)   NOT NULL CONSTRAINT DF_KB_ServiceAreas_CreatedUtc DEFAULT SYSUTCDATETIME(),
    RowVersion      ROWVERSION      NOT NULL,
    CONSTRAINT PK_KB_ServiceAreas PRIMARY KEY CLUSTERED (TenantId, ServiceAreaId),
    CONSTRAINT FK_KB_ServiceAreas_Tenant FOREIGN KEY (TenantId) REFERENCES dbo.KB_Tenants (TenantId),
    CONSTRAINT CK_KB_ServiceAreas_Travel CHECK (TravelMinutes IS NULL OR TravelMinutes BETWEEN 0 AND 480)
);
GO

-- Prefixes are stored upper case without spaces ("SW1A", "75011").
CREATE TABLE dbo.KB_ServiceAreaPostcodes
(
    TenantId       INT           NOT NULL,
    ServiceAreaId  INT           NOT NULL,
    Prefix         VARCHAR (10)  NOT NULL,
    CONSTRAINT PK_KB_ServiceAreaPostcodes PRIMARY KEY CLUSTERED (TenantId, ServiceAreaId, Prefix),
    CONSTRAINT FK_KB_ServiceAreaPostcodes_Area FOREIGN KEY (TenantId, ServiceAreaId) REFERENCES dbo.KB_ServiceAreas (TenantId, ServiceAreaId),
    CONSTRAINT CK_KB_ServiceAreaPostcodes_Prefix CHECK (LEN(Prefix) BETWEEN 1 AND 10 AND Prefix NOT LIKE '%[^A-Z0-9]%')
);
GO

CREATE TABLE dbo.KB_StaffServiceAreas
(
    TenantId       INT  NOT NULL,
    StaffId        INT  NOT NULL,
    ServiceAreaId  INT  NOT NULL,
    CONSTRAINT PK_KB_StaffServiceAreas PRIMARY KEY CLUSTERED (TenantId, ServiceAreaId, StaffId),
    CONSTRAINT FK_KB_StaffServiceAreas_Staff FOREIGN KEY (TenantId, StaffId) REFERENCES dbo.KB_Staff (TenantId, StaffId),
    CONSTRAINT FK_KB_StaffServiceAreas_Area FOREIGN KEY (TenantId, ServiceAreaId) REFERENCES dbo.KB_ServiceAreas (TenantId, ServiceAreaId)
);
GO

-- Resource combinations -----------------------------------------------------------------------------
-- Resources of one type that can be booked together as one larger space (two rooms with a folding wall, two
-- tables pushed together). Booking a combination holds every member.
CREATE TABLE dbo.KB_ResourceCombinations
(
    TenantId               INT             NOT NULL,
    ResourceCombinationId  INT             IDENTITY (1, 1) NOT NULL,
    ResourceTypeId         INT             NOT NULL,
    Name                   NVARCHAR (200)  NOT NULL,
    IsActive               BIT             NOT NULL CONSTRAINT DF_KB_ResourceCombinations_IsActive DEFAULT 1,
    SortOrder              SMALLINT        NOT NULL CONSTRAINT DF_KB_ResourceCombinations_SortOrder DEFAULT 0,
    CreatedUtc             DATETIME2 (0)   NOT NULL CONSTRAINT DF_KB_ResourceCombinations_CreatedUtc DEFAULT SYSUTCDATETIME(),
    RowVersion             ROWVERSION      NOT NULL,
    CONSTRAINT PK_KB_ResourceCombinations PRIMARY KEY CLUSTERED (TenantId, ResourceCombinationId),
    CONSTRAINT FK_KB_ResourceCombinations_Type FOREIGN KEY (TenantId, ResourceTypeId) REFERENCES dbo.KB_ResourceTypes (TenantId, ResourceTypeId)
);
GO

CREATE TABLE dbo.KB_ResourceCombinationMembers
(
    TenantId               INT  NOT NULL,
    ResourceCombinationId  INT  NOT NULL,
    ResourceId             INT  NOT NULL,
    CONSTRAINT PK_KB_ResourceCombinationMembers PRIMARY KEY CLUSTERED (TenantId, ResourceCombinationId, ResourceId),
    CONSTRAINT FK_KB_ResourceCombinationMembers_Combination FOREIGN KEY (TenantId, ResourceCombinationId) REFERENCES dbo.KB_ResourceCombinations (TenantId, ResourceCombinationId),
    CONSTRAINT FK_KB_ResourceCombinationMembers_Resource FOREIGN KEY (TenantId, ResourceId) REFERENCES dbo.KB_Resources (TenantId, ResourceId)
);
GO

-- Table types ---------------------------------------------------------------------------------------
CREATE TYPE dbo.KB_TT_Text AS TABLE
(
    Value  NVARCHAR (100)  NOT NULL PRIMARY KEY
);
GO
