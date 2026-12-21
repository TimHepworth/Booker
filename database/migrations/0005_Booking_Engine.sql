/*
0005: Generic booking engine (Phase 4). Appointment statuses and transitions (platform data), appointments,
their services, staff and resource allocations, attendees and status history; the transactional outbox;
per-requirement offsets on service requirements; staff and resource price overrides for a service.
See docs/DATABASE.md §4.8 and docs/ARCHITECTURE.md §7. Every appointment table is tenant-owned and every
relationship is a composite foreign key that includes TenantId.
Recovery: new tables only, plus nullable or defaulted columns on KB_ServiceRequirements and KB_StaffServices.
*/

-- Requirement offsets -------------------------------------------------------------------------------
-- A requirement may hold its staff or resource for only part of the service: from OffsetMinutes after the
-- service starts, for DurationMinutes (NULL = to the end of the service). Existing rows hold for the whole service.
ALTER TABLE dbo.KB_ServiceRequirements ADD
    OffsetMinutes    SMALLINT NOT NULL CONSTRAINT DF_KB_ServiceRequirements_Offset DEFAULT 0,
    DurationMinutes  SMALLINT NULL;
GO
ALTER TABLE dbo.KB_ServiceRequirements ADD
    CONSTRAINT CK_KB_ServiceRequirements_Span CHECK (OffsetMinutes BETWEEN 0 AND 1435 AND (DurationMinutes IS NULL OR DurationMinutes BETWEEN 5 AND 1440));
GO

-- The requirement table type gains the two columns. The two procedures that take it are dropped first; their
-- files changed in the same release, so the migration runner creates them again straight after the migrations.
DROP PROCEDURE IF EXISTS dbo.KB_SP_Service_Create;
DROP PROCEDURE IF EXISTS dbo.KB_SP_Service_Update;
GO
DROP TYPE dbo.KB_TT_ServiceRequirement;
GO
CREATE TYPE dbo.KB_TT_ServiceRequirement AS TABLE
(
    Ordinal          TINYINT      NOT NULL PRIMARY KEY,
    Kind             VARCHAR (10) NOT NULL,
    ResourceTypeId   INT          NULL,
    Quantity         TINYINT      NOT NULL,
    OffsetMinutes    SMALLINT     NOT NULL,
    DurationMinutes  SMALLINT     NULL
);
GO

-- Price overrides -----------------------------------------------------------------------------------
-- A staff member's own price (or hourly rate, for PerHour services) for a service.
ALTER TABLE dbo.KB_StaffServices ADD PriceOverride DECIMAL (19, 4) NULL;
GO
ALTER TABLE dbo.KB_StaffServices ADD CONSTRAINT CK_KB_StaffServices_Price CHECK (PriceOverride IS NULL OR PriceOverride >= 0);
GO

-- Which resources can satisfy a service's resource requirements, with an optional price (or hourly rate) per
-- resource. When a service has no rows here, any active resource of the required type qualifies.
CREATE TABLE dbo.KB_ServiceResources
(
    TenantId       INT              NOT NULL,
    ServiceId      INT              NOT NULL,
    ResourceId     INT              NOT NULL,
    PriceOverride  DECIMAL (19, 4)  NULL,
    CONSTRAINT PK_KB_ServiceResources PRIMARY KEY CLUSTERED (TenantId, ServiceId, ResourceId),
    CONSTRAINT FK_KB_ServiceResources_Service FOREIGN KEY (TenantId, ServiceId) REFERENCES dbo.KB_Services (TenantId, ServiceId),
    CONSTRAINT FK_KB_ServiceResources_Resource FOREIGN KEY (TenantId, ResourceId) REFERENCES dbo.KB_Resources (TenantId, ResourceId),
    CONSTRAINT CK_KB_ServiceResources_Price CHECK (PriceOverride IS NULL OR PriceOverride >= 0)
);
GO

-- Statuses (platform data, seeded by seed/006_AppointmentStatuses.sql) ------------------------------
-- The engine reads behaviour flags, never status names (ARCHITECTURE §7.5).
CREATE TABLE dbo.KB_AppointmentStatuses
(
    StatusCode        VARCHAR (20)  NOT NULL,
    BlocksCapacity    BIT           NOT NULL,
    IsTerminal        BIT           NOT NULL,
    IsCancellation    BIT           NOT NULL,
    CountsAsAttended  BIT           NOT NULL,
    IsSystem          BIT           NOT NULL,
    SortOrder         SMALLINT      NOT NULL,
    CONSTRAINT PK_KB_AppointmentStatuses PRIMARY KEY CLUSTERED (StatusCode)
);
GO

CREATE TABLE dbo.KB_AppointmentStatusTransitions
(
    FromStatusCode  VARCHAR (20)  NOT NULL,
    ToStatusCode    VARCHAR (20)  NOT NULL,
    CONSTRAINT PK_KB_AppointmentStatusTransitions PRIMARY KEY CLUSTERED (FromStatusCode, ToStatusCode),
    CONSTRAINT FK_KB_AppointmentStatusTransitions_From FOREIGN KEY (FromStatusCode) REFERENCES dbo.KB_AppointmentStatuses (StatusCode),
    CONSTRAINT FK_KB_AppointmentStatusTransitions_To FOREIGN KEY (ToStatusCode) REFERENCES dbo.KB_AppointmentStatuses (StatusCode)
);
GO

-- Appointments --------------------------------------------------------------------------------------
-- Prices, durations and buffers are a snapshot taken at booking time. One-to-one bookings have Capacity 1.
CREATE TABLE dbo.KB_Appointments
(
    TenantId          INT               NOT NULL,
    AppointmentId     BIGINT            IDENTITY (1, 1) NOT NULL,
    PublicId          UNIQUEIDENTIFIER  NOT NULL CONSTRAINT DF_KB_Appointments_PublicId DEFAULT NEWSEQUENTIALID(),
    BookingReference  VARCHAR (10)      NOT NULL,
    LocationId        INT               NULL,
    AddressId         BIGINT            NULL,
    StartUtc          DATETIME2 (0)     NOT NULL,
    EndUtc            DATETIME2 (0)     NOT NULL,
    TimeZoneId        VARCHAR (64)      NOT NULL,
    StatusCode        VARCHAR (20)      NOT NULL,
    SubStatusCode     VARCHAR (50)      NULL,
    Capacity          SMALLINT          NOT NULL CONSTRAINT DF_KB_Appointments_Capacity DEFAULT 1,
    PriceAmount       DECIMAL (19, 4)   NULL,
    CurrencyCode      CHAR (3)          NOT NULL,
    DepositAmount     DECIMAL (19, 4)   NOT NULL CONSTRAINT DF_KB_Appointments_Deposit DEFAULT 0,
    HoldExpiresUtc    DATETIME2 (0)     NULL,
    Source            VARCHAR (10)      NOT NULL,
    Title             NVARCHAR (200)    NULL,
    InternalNotes     NVARCHAR (2000)   NULL,
    CreatedUtc        DATETIME2 (0)     NOT NULL CONSTRAINT DF_KB_Appointments_CreatedUtc DEFAULT SYSUTCDATETIME(),
    CreatedByUserId   BIGINT            NULL,
    ModifiedUtc       DATETIME2 (0)     NULL,
    ModifiedByUserId  BIGINT            NULL,
    RowVersion        ROWVERSION        NOT NULL,
    CONSTRAINT PK_KB_Appointments PRIMARY KEY CLUSTERED (TenantId, AppointmentId),
    CONSTRAINT UQ_KB_Appointments_PublicId UNIQUE (PublicId),
    CONSTRAINT UQ_KB_Appointments_Reference UNIQUE (TenantId, BookingReference),
    CONSTRAINT FK_KB_Appointments_Tenant FOREIGN KEY (TenantId) REFERENCES dbo.KB_Tenants (TenantId),
    CONSTRAINT FK_KB_Appointments_Location FOREIGN KEY (TenantId, LocationId) REFERENCES dbo.KB_Locations (TenantId, LocationId),
    CONSTRAINT FK_KB_Appointments_Address FOREIGN KEY (TenantId, AddressId) REFERENCES dbo.KB_Addresses (TenantId, AddressId),
    CONSTRAINT FK_KB_Appointments_Status FOREIGN KEY (StatusCode) REFERENCES dbo.KB_AppointmentStatuses (StatusCode),
    CONSTRAINT CK_KB_Appointments_Span CHECK (EndUtc > StartUtc AND DATEDIFF (MINUTE, StartUtc, EndUtc) <= 1440),
    CONSTRAINT CK_KB_Appointments_Capacity CHECK (Capacity BETWEEN 1 AND 1000),
    CONSTRAINT CK_KB_Appointments_Money CHECK ((PriceAmount IS NULL OR PriceAmount >= 0) AND DepositAmount >= 0),
    CONSTRAINT CK_KB_Appointments_Source CHECK (Source IN ('Staff', 'Public', 'Recurrence', 'Api')),
    CONSTRAINT CK_KB_Appointments_Hold CHECK ((StatusCode = 'Reserved' AND HoldExpiresUtc IS NOT NULL) OR (StatusCode <> 'Reserved' AND HoldExpiresUtc IS NULL))
);
GO
CREATE INDEX IX_KB_Appointments_Tenant_Start ON dbo.KB_Appointments (TenantId, StartUtc) INCLUDE (EndUtc, StatusCode);
CREATE INDEX IX_KB_Appointments_Holds ON dbo.KB_Appointments (HoldExpiresUtc) WHERE HoldExpiresUtc IS NOT NULL;
GO

CREATE TABLE dbo.KB_AppointmentServices
(
    TenantId              INT              NOT NULL,
    AppointmentServiceId  BIGINT           IDENTITY (1, 1) NOT NULL,
    AppointmentId         BIGINT           NOT NULL,
    SequenceNo            TINYINT          NOT NULL,
    ServiceId             INT              NOT NULL,
    ServiceName           NVARCHAR (200)   NOT NULL,
    StartOffsetMinutes    SMALLINT         NOT NULL,
    DurationMinutes       SMALLINT         NOT NULL,
    PreparationMinutes    SMALLINT         NOT NULL,
    CleanupMinutes        SMALLINT         NOT NULL,
    PricingMode           VARCHAR (10)     NOT NULL,
    PriceAmount           DECIMAL (19, 4)  NULL,
    CONSTRAINT PK_KB_AppointmentServices PRIMARY KEY CLUSTERED (TenantId, AppointmentServiceId),
    CONSTRAINT UQ_KB_AppointmentServices_Sequence UNIQUE (TenantId, AppointmentId, SequenceNo),
    CONSTRAINT FK_KB_AppointmentServices_Appointment FOREIGN KEY (TenantId, AppointmentId) REFERENCES dbo.KB_Appointments (TenantId, AppointmentId),
    CONSTRAINT FK_KB_AppointmentServices_Service FOREIGN KEY (TenantId, ServiceId) REFERENCES dbo.KB_Services (TenantId, ServiceId),
    CONSTRAINT CK_KB_AppointmentServices_PricingMode CHECK (PricingMode IN ('Fixed', 'PerHour', 'Free'))
);
GO

-- Allocations: the interval each staff member or resource is held, and the blocked interval including
-- buffers (ADR-011). Only active allocations whose hold has not expired count in the conflict check.
CREATE TABLE dbo.KB_AppointmentStaff
(
    TenantId            INT            NOT NULL,
    AppointmentStaffId  BIGINT         IDENTITY (1, 1) NOT NULL,
    AppointmentId       BIGINT         NOT NULL,
    StaffId             INT            NOT NULL,
    SequenceNo          TINYINT        NOT NULL,
    StartUtc            DATETIME2 (0)  NOT NULL,
    EndUtc              DATETIME2 (0)  NOT NULL,
    BlockStartUtc       DATETIME2 (0)  NOT NULL,
    BlockEndUtc         DATETIME2 (0)  NOT NULL,
    IsActive            BIT            NOT NULL,
    HoldExpiresUtc      DATETIME2 (0)  NULL,
    CONSTRAINT PK_KB_AppointmentStaff PRIMARY KEY CLUSTERED (TenantId, AppointmentStaffId),
    CONSTRAINT FK_KB_AppointmentStaff_Appointment FOREIGN KEY (TenantId, AppointmentId) REFERENCES dbo.KB_Appointments (TenantId, AppointmentId),
    CONSTRAINT FK_KB_AppointmentStaff_Staff FOREIGN KEY (TenantId, StaffId) REFERENCES dbo.KB_Staff (TenantId, StaffId),
    CONSTRAINT CK_KB_AppointmentStaff_Span CHECK (BlockStartUtc <= StartUtc AND StartUtc < EndUtc AND EndUtc <= BlockEndUtc
                                                  AND DATEDIFF (MINUTE, BlockStartUtc, BlockEndUtc) <= 2880)
);
GO
CREATE INDEX IX_KB_AppointmentStaff_Block ON dbo.KB_AppointmentStaff (TenantId, StaffId, BlockStartUtc) INCLUDE (BlockEndUtc, IsActive, HoldExpiresUtc, AppointmentId);
CREATE INDEX IX_KB_AppointmentStaff_Appointment ON dbo.KB_AppointmentStaff (TenantId, AppointmentId);
GO

CREATE TABLE dbo.KB_AppointmentResources
(
    TenantId               INT            NOT NULL,
    AppointmentResourceId  BIGINT         IDENTITY (1, 1) NOT NULL,
    AppointmentId          BIGINT         NOT NULL,
    ResourceId             INT            NOT NULL,
    SequenceNo             TINYINT        NOT NULL,
    Quantity               SMALLINT       NOT NULL,
    StartUtc               DATETIME2 (0)  NOT NULL,
    EndUtc                 DATETIME2 (0)  NOT NULL,
    BlockStartUtc          DATETIME2 (0)  NOT NULL,
    BlockEndUtc            DATETIME2 (0)  NOT NULL,
    IsActive               BIT            NOT NULL,
    HoldExpiresUtc         DATETIME2 (0)  NULL,
    CONSTRAINT PK_KB_AppointmentResources PRIMARY KEY CLUSTERED (TenantId, AppointmentResourceId),
    CONSTRAINT FK_KB_AppointmentResources_Appointment FOREIGN KEY (TenantId, AppointmentId) REFERENCES dbo.KB_Appointments (TenantId, AppointmentId),
    CONSTRAINT FK_KB_AppointmentResources_Resource FOREIGN KEY (TenantId, ResourceId) REFERENCES dbo.KB_Resources (TenantId, ResourceId),
    CONSTRAINT CK_KB_AppointmentResources_Quantity CHECK (Quantity BETWEEN 1 AND 1000),
    CONSTRAINT CK_KB_AppointmentResources_Span CHECK (BlockStartUtc <= StartUtc AND StartUtc < EndUtc AND EndUtc <= BlockEndUtc
                                                      AND DATEDIFF (MINUTE, BlockStartUtc, BlockEndUtc) <= 2880)
);
GO
CREATE INDEX IX_KB_AppointmentResources_Block ON dbo.KB_AppointmentResources (TenantId, ResourceId, BlockStartUtc) INCLUDE (BlockEndUtc, IsActive, HoldExpiresUtc, Quantity, AppointmentId);
CREATE INDEX IX_KB_AppointmentResources_Appointment ON dbo.KB_AppointmentResources (TenantId, AppointmentId);
GO

-- Customers attending. One row for a one-to-one booking; up to Capacity places for a group session.
CREATE TABLE dbo.KB_AppointmentAttendees
(
    TenantId               INT            NOT NULL,
    AppointmentAttendeeId  BIGINT         IDENTITY (1, 1) NOT NULL,
    AppointmentId          BIGINT         NOT NULL,
    CustomerId             BIGINT         NOT NULL,
    ServiceRecipientId     BIGINT         NULL,
    IsPrimary              BIT            NOT NULL,
    Places                 SMALLINT       NOT NULL CONSTRAINT DF_KB_AppointmentAttendees_Places DEFAULT 1,
    AttendanceStatus       VARCHAR (10)   NULL,
    BookedUtc              DATETIME2 (0)  NOT NULL CONSTRAINT DF_KB_AppointmentAttendees_BookedUtc DEFAULT SYSUTCDATETIME(),
    CancelledUtc           DATETIME2 (0)  NULL,
    CONSTRAINT PK_KB_AppointmentAttendees PRIMARY KEY CLUSTERED (TenantId, AppointmentAttendeeId),
    CONSTRAINT FK_KB_AppointmentAttendees_Appointment FOREIGN KEY (TenantId, AppointmentId) REFERENCES dbo.KB_Appointments (TenantId, AppointmentId),
    CONSTRAINT FK_KB_AppointmentAttendees_Customer FOREIGN KEY (TenantId, CustomerId) REFERENCES dbo.KB_Customers (TenantId, CustomerId),
    CONSTRAINT FK_KB_AppointmentAttendees_Recipient FOREIGN KEY (TenantId, ServiceRecipientId) REFERENCES dbo.KB_ServiceRecipients (TenantId, ServiceRecipientId),
    CONSTRAINT CK_KB_AppointmentAttendees_Places CHECK (Places BETWEEN 1 AND 1000)
);
GO
CREATE INDEX IX_KB_AppointmentAttendees_Appointment ON dbo.KB_AppointmentAttendees (TenantId, AppointmentId);
CREATE INDEX IX_KB_AppointmentAttendees_Tenant_Customer ON dbo.KB_AppointmentAttendees (TenantId, CustomerId, AppointmentId);
GO

CREATE TABLE dbo.KB_AppointmentStatusHistory
(
    TenantId                    INT             NOT NULL,
    AppointmentStatusHistoryId  BIGINT          IDENTITY (1, 1) NOT NULL,
    AppointmentId               BIGINT          NOT NULL,
    FromStatusCode              VARCHAR (20)    NULL,
    ToStatusCode                VARCHAR (20)    NOT NULL,
    SubStatusCode               VARCHAR (50)    NULL,
    Reason                      NVARCHAR (500)  NULL,
    ChangedUtc                  DATETIME2 (0)   NOT NULL CONSTRAINT DF_KB_AppointmentStatusHistory_ChangedUtc DEFAULT SYSUTCDATETIME(),
    ChangedByUserId             BIGINT          NULL,
    CONSTRAINT PK_KB_AppointmentStatusHistory PRIMARY KEY CLUSTERED (TenantId, AppointmentStatusHistoryId),
    CONSTRAINT FK_KB_AppointmentStatusHistory_Appointment FOREIGN KEY (TenantId, AppointmentId) REFERENCES dbo.KB_Appointments (TenantId, AppointmentId)
);
GO
CREATE INDEX IX_KB_AppointmentStatusHistory_Appointment ON dbo.KB_AppointmentStatusHistory (TenantId, AppointmentId);
GO

-- Outbox --------------------------------------------------------------------------------------------
-- Written in the same transaction as the change it describes; read by background workers (notifications).
CREATE TABLE dbo.KB_OutboxEvents
(
    OutboxEventId  BIGINT          IDENTITY (1, 1) NOT NULL,
    TenantId       INT             NOT NULL,
    EventType      VARCHAR (50)    NOT NULL,
    AggregateType  VARCHAR (30)    NOT NULL,
    AggregateId    BIGINT          NOT NULL,
    PayloadJson    NVARCHAR (MAX)  NULL,
    CreatedUtc     DATETIME2 (3)   NOT NULL CONSTRAINT DF_KB_OutboxEvents_CreatedUtc DEFAULT SYSUTCDATETIME(),
    ProcessedUtc   DATETIME2 (3)   NULL,
    Attempts       SMALLINT        NOT NULL CONSTRAINT DF_KB_OutboxEvents_Attempts DEFAULT 0,
    CONSTRAINT PK_KB_OutboxEvents PRIMARY KEY CLUSTERED (OutboxEventId),
    CONSTRAINT FK_KB_OutboxEvents_Tenant FOREIGN KEY (TenantId) REFERENCES dbo.KB_Tenants (TenantId),
    CONSTRAINT CK_KB_OutboxEvents_Payload CHECK (PayloadJson IS NULL OR ISJSON(PayloadJson) = 1)
);
GO
CREATE INDEX IX_KB_OutboxEvents_Pending ON dbo.KB_OutboxEvents (OutboxEventId) WHERE ProcessedUtc IS NULL;
CREATE INDEX IX_KB_OutboxEvents_Aggregate ON dbo.KB_OutboxEvents (TenantId, AggregateType, AggregateId);
GO

-- Table types ---------------------------------------------------------------------------------------
CREATE TYPE dbo.KB_TT_AppointmentService AS TABLE
(
    SequenceNo          TINYINT          NOT NULL PRIMARY KEY,
    ServiceId           INT              NOT NULL,
    StartOffsetMinutes  SMALLINT         NOT NULL,
    DurationMinutes     SMALLINT         NOT NULL,
    PreparationMinutes  SMALLINT         NOT NULL,
    CleanupMinutes      SMALLINT         NOT NULL,
    PricingMode         VARCHAR (10)     NOT NULL,
    PriceAmount         DECIMAL (19, 4)  NULL
);
GO

-- One staff member or resource held for one span. OwnerId is a StaffId or a ResourceId.
CREATE TYPE dbo.KB_TT_Allocation AS TABLE
(
    RowNo          SMALLINT       NOT NULL PRIMARY KEY,
    OwnerId        INT            NOT NULL,
    SequenceNo     TINYINT        NOT NULL,
    Quantity       SMALLINT       NOT NULL,
    StartUtc       DATETIME2 (0)  NOT NULL,
    EndUtc         DATETIME2 (0)  NOT NULL,
    BlockStartUtc  DATETIME2 (0)  NOT NULL,
    BlockEndUtc    DATETIME2 (0)  NOT NULL
);
GO

CREATE TYPE dbo.KB_TT_Attendee AS TABLE
(
    RowNo               SMALLINT  NOT NULL PRIMARY KEY,
    CustomerId          BIGINT    NOT NULL,
    ServiceRecipientId  BIGINT    NULL,
    IsPrimary           BIT       NOT NULL,
    Places              SMALLINT  NOT NULL
);
GO

-- An id with an optional amount (resource price overrides).
CREATE TYPE dbo.KB_TT_IdAmount AS TABLE
(
    Id      BIGINT           NOT NULL PRIMARY KEY,
    Amount  DECIMAL (19, 4)  NULL
);
GO
