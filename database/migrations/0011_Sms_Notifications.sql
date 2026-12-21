/*
0011: SMS reminders and the notification pipeline (Phase 12). Per-business SMS settings and reminder rules,
notification templates (platform defaults and business overrides, per culture), one durable notification queue for
SMS to customers and email to the business, the SMS messages sent and their delivery events, low-balance alert
state, and the settings for optional automatic top-up. See docs/SMS.md §4–§8 and DATABASE.md §4.11.
Recovery: new tables only; existing businesses get default settings (everything off), two reminder rules (24 h
and 2 h, used once reminders are switched on) and the default low-balance thresholds.
*/

CREATE TABLE dbo.KB_SmsSettings
(
    TenantId                  INT              NOT NULL,
    RemindersEnabled          BIT              NOT NULL CONSTRAINT DF_KB_SmsSettings_Reminders DEFAULT 0,
    ConfirmationsEnabled      BIT              NOT NULL CONSTRAINT DF_KB_SmsSettings_Confirmations DEFAULT 0,
    CancellationsEnabled      BIT              NOT NULL CONSTRAINT DF_KB_SmsSettings_Cancellations DEFAULT 0,
    ReschedulesEnabled        BIT              NOT NULL CONSTRAINT DF_KB_SmsSettings_Reschedules DEFAULT 0,
    SenderId                  VARCHAR (11)     NULL,
    AutoTopUpEnabled          BIT              NOT NULL CONSTRAINT DF_KB_SmsSettings_AutoTopUp DEFAULT 0,
    AutoTopUpThreshold        INT              NULL,
    AutoTopUpPackageCode      VARCHAR (30)     NULL,
    AutoTopUpMonthlyLimit     DECIMAL (10, 2)  NULL,
    AutoTopUpMaxPerMonth      TINYINT          NULL,
    AutoTopUpNotify           BIT              NOT NULL CONSTRAINT DF_KB_SmsSettings_AutoTopUpNotify DEFAULT 1,
    StripePaymentMethodId     VARCHAR (100)    NULL,
    AutoTopUpConsentUtc       DATETIME2 (0)    NULL,
    AutoTopUpConsentByUserId  BIGINT           NULL,
    AutoTopUpConsentVersion   VARCHAR (20)     NULL,
    AutoTopUpPausedReason     VARCHAR (50)     NULL,
    ModifiedUtc               DATETIME2 (0)    NULL,
    ModifiedByUserId          BIGINT           NULL,
    RowVersion                ROWVERSION       NOT NULL,
    CONSTRAINT PK_KB_SmsSettings PRIMARY KEY CLUSTERED (TenantId),
    CONSTRAINT FK_KB_SmsSettings_Tenant FOREIGN KEY (TenantId) REFERENCES dbo.KB_Tenants (TenantId),
    CONSTRAINT CK_KB_SmsSettings_AutoTopUp CHECK (AutoTopUpEnabled = 0 OR (AutoTopUpThreshold >= 0 AND AutoTopUpPackageCode IS NOT NULL
        AND AutoTopUpMonthlyLimit > 0 AND AutoTopUpMaxPerMonth BETWEEN 1 AND 20 AND AutoTopUpConsentUtc IS NOT NULL))
);
GO

-- Reminder lead times (spec §27: for example 24 hours and 2 hours before).
CREATE TABLE dbo.KB_SmsReminderRules
(
    TenantId           INT            NOT NULL,
    SmsReminderRuleId  INT            IDENTITY (1, 1) NOT NULL,
    LeadMinutes        INT            NOT NULL,
    IsActive           BIT            NOT NULL CONSTRAINT DF_KB_SmsReminderRules_IsActive DEFAULT 1,
    CreatedUtc         DATETIME2 (0)  NOT NULL CONSTRAINT DF_KB_SmsReminderRules_CreatedUtc DEFAULT SYSUTCDATETIME(),
    CONSTRAINT PK_KB_SmsReminderRules PRIMARY KEY CLUSTERED (TenantId, SmsReminderRuleId),
    CONSTRAINT UQ_KB_SmsReminderRules_Lead UNIQUE (TenantId, LeadMinutes),
    CONSTRAINT FK_KB_SmsReminderRules_Settings FOREIGN KEY (TenantId) REFERENCES dbo.KB_SmsSettings (TenantId),
    CONSTRAINT CK_KB_SmsReminderRules_Lead CHECK (LeadMinutes BETWEEN 30 AND 10080)
);
GO

-- Low-balance alert thresholds (spec §28). A threshold fires once when the balance falls to it and re-arms when the
-- balance rises above it again.
CREATE TABLE dbo.KB_SmsBalanceNotifications
(
    TenantId         INT            NOT NULL,
    Threshold        INT            NOT NULL,
    IsArmed          BIT            NOT NULL CONSTRAINT DF_KB_SmsBalanceNotifications_IsArmed DEFAULT 0,
    LastNotifiedUtc  DATETIME2 (0)  NULL,
    CONSTRAINT PK_KB_SmsBalanceNotifications PRIMARY KEY CLUSTERED (TenantId, Threshold),
    CONSTRAINT FK_KB_SmsBalanceNotifications_Settings FOREIGN KEY (TenantId) REFERENCES dbo.KB_SmsSettings (TenantId),
    CONSTRAINT CK_KB_SmsBalanceNotifications_Threshold CHECK (Threshold BETWEEN 0 AND 100000)
);
GO

-- Message wording per kind, channel and culture. TenantId NULL is the platform default; a business may override the
-- SMS wording. Only safe tokens are replaced ({BusinessName}, {Date}, {Time}, {StaffFirstName}, {CustomerFirstName}).
CREATE TABLE dbo.KB_NotificationTemplates
(
    NotificationTemplateId  INT              IDENTITY (1, 1) NOT NULL,
    TenantId                INT              NULL,
    Kind                    VARCHAR (30)     NOT NULL,
    Channel                 VARCHAR (5)      NOT NULL,
    Culture                 VARCHAR (10)     NOT NULL,
    Subject                 NVARCHAR (200)   NULL,
    Body                    NVARCHAR (1000)  NOT NULL,
    ModifiedUtc             DATETIME2 (0)    NOT NULL CONSTRAINT DF_KB_NotificationTemplates_ModifiedUtc DEFAULT SYSUTCDATETIME(),
    ModifiedByUserId        BIGINT           NULL,
    CONSTRAINT PK_KB_NotificationTemplates PRIMARY KEY CLUSTERED (NotificationTemplateId),
    CONSTRAINT FK_KB_NotificationTemplates_Tenant FOREIGN KEY (TenantId) REFERENCES dbo.KB_Tenants (TenantId),
    CONSTRAINT CK_KB_NotificationTemplates_Channel CHECK (Channel IN ('Sms', 'Email')),
    CONSTRAINT CK_KB_NotificationTemplates_Kind CHECK (Kind IN ('Confirmation', 'Reminder', 'Cancellation', 'Reschedule',
        'LowBalance', 'SmsNotSent', 'AutoTopUpSucceeded', 'AutoTopUpFailed')),
    CONSTRAINT CK_KB_NotificationTemplates_Culture CHECK (Culture IN ('en-GB', 'fr-FR'))
);
GO
CREATE UNIQUE INDEX UX_KB_NotificationTemplates_Platform ON dbo.KB_NotificationTemplates (Kind, Channel, Culture) WHERE TenantId IS NULL;
CREATE UNIQUE INDEX UX_KB_NotificationTemplates_Tenant ON dbo.KB_NotificationTemplates (TenantId, Kind, Channel, Culture) WHERE TenantId IS NOT NULL;
GO

-- The durable notification queue (spec §30): one row per message to send, created once per idempotency key.
CREATE TABLE dbo.KB_NotificationQueue
(
    NotificationQueueId  BIGINT           IDENTITY (1, 1) NOT NULL,
    TenantId             INT              NOT NULL,
    Kind                 VARCHAR (30)     NOT NULL,
    Channel              VARCHAR (5)      NOT NULL,
    AppointmentId        BIGINT           NULL,
    CustomerId           BIGINT           NULL,
    SmsReminderRuleId    INT              NULL,
    AppointmentStartUtc  DATETIME2 (0)    NULL,
    ScheduledForUtc      DATETIME2 (0)    NOT NULL,
    StaleAfterUtc        DATETIME2 (0)    NULL,
    IdempotencyKey       VARCHAR (200)    NOT NULL,
    DataJson             NVARCHAR (400)   NULL,
    StatusCode           VARCHAR (30)     NOT NULL CONSTRAINT DF_KB_NotificationQueue_Status DEFAULT 'Pending',
    Reason               VARCHAR (50)     NULL,
    Attempts             SMALLINT         NOT NULL CONSTRAINT DF_KB_NotificationQueue_Attempts DEFAULT 0,
    NextAttemptUtc       DATETIME2 (0)    NOT NULL CONSTRAINT DF_KB_NotificationQueue_NextAttempt DEFAULT SYSUTCDATETIME(),
    LeaseUntilUtc        DATETIME2 (0)    NULL,
    LastError            NVARCHAR (400)   NULL,
    CreatedUtc           DATETIME2 (3)    NOT NULL CONSTRAINT DF_KB_NotificationQueue_CreatedUtc DEFAULT SYSUTCDATETIME(),
    CompletedUtc         DATETIME2 (0)    NULL,
    CONSTRAINT PK_KB_NotificationQueue PRIMARY KEY CLUSTERED (NotificationQueueId),
    CONSTRAINT UQ_KB_NotificationQueue_Key UNIQUE (IdempotencyKey),
    CONSTRAINT FK_KB_NotificationQueue_Tenant FOREIGN KEY (TenantId) REFERENCES dbo.KB_Tenants (TenantId),
    CONSTRAINT FK_KB_NotificationQueue_Appointment FOREIGN KEY (TenantId, AppointmentId) REFERENCES dbo.KB_Appointments (TenantId, AppointmentId),
    CONSTRAINT FK_KB_NotificationQueue_Customer FOREIGN KEY (TenantId, CustomerId) REFERENCES dbo.KB_Customers (TenantId, CustomerId),
    CONSTRAINT CK_KB_NotificationQueue_Channel CHECK (Channel IN ('Sms', 'Email')),
    CONSTRAINT CK_KB_NotificationQueue_Status CHECK (StatusCode IN ('Pending', 'Processing', 'Sent', 'Skipped', 'Cancelled', 'Failed',
        'FailedInsufficientCredits')),
    CONSTRAINT CK_KB_NotificationQueue_Data CHECK (DataJson IS NULL OR ISJSON(DataJson) = 1)
);
GO
CREATE INDEX IX_KB_NotificationQueue_Due ON dbo.KB_NotificationQueue (NextAttemptUtc, ScheduledForUtc) WHERE StatusCode IN ('Pending', 'Processing');
CREATE INDEX IX_KB_NotificationQueue_Appointment ON dbo.KB_NotificationQueue (TenantId, AppointmentId) INCLUDE (StatusCode, Kind) WHERE AppointmentId IS NOT NULL;
CREATE INDEX IX_KB_NotificationQueue_Tenant ON dbo.KB_NotificationQueue (TenantId, NotificationQueueId DESC);
GO

-- SMS messages as sent (spec §27 status tracking). The number is stored as sent, in E.164.
CREATE TABLE dbo.KB_SmsMessages
(
    TenantId             INT              NOT NULL,
    SmsMessageId         BIGINT           IDENTITY (1, 1) NOT NULL,
    NotificationQueueId  BIGINT           NOT NULL,
    CustomerId           BIGINT           NULL,
    ToNumber             VARCHAR (20)     NOT NULL,
    Body                 NVARCHAR (1000)  NOT NULL,
    Encoding             VARCHAR (5)      NOT NULL,
    SegmentsEstimated    INT              NOT NULL,
    SegmentsBilled       INT              NULL,
    CreditReference      VARCHAR (100)    NULL,
    ProviderCode         VARCHAR (20)     NOT NULL,
    ProviderMessageId    VARCHAR (64)     NULL,
    StatusCode           VARCHAR (20)     NOT NULL CONSTRAINT DF_KB_SmsMessages_Status DEFAULT 'Pending',
    ErrorCode            VARCHAR (20)     NULL,
    CreditsSettled       BIT              NOT NULL CONSTRAINT DF_KB_SmsMessages_Settled DEFAULT 0,
    CreatedUtc           DATETIME2 (3)    NOT NULL CONSTRAINT DF_KB_SmsMessages_CreatedUtc DEFAULT SYSUTCDATETIME(),
    SubmittedUtc         DATETIME2 (0)    NULL,
    UpdatedUtc           DATETIME2 (0)    NULL,
    CONSTRAINT PK_KB_SmsMessages PRIMARY KEY CLUSTERED (TenantId, SmsMessageId),
    CONSTRAINT UQ_KB_SmsMessages_Queue UNIQUE (NotificationQueueId),
    CONSTRAINT FK_KB_SmsMessages_Queue FOREIGN KEY (NotificationQueueId) REFERENCES dbo.KB_NotificationQueue (NotificationQueueId),
    CONSTRAINT FK_KB_SmsMessages_Customer FOREIGN KEY (TenantId, CustomerId) REFERENCES dbo.KB_Customers (TenantId, CustomerId),
    CONSTRAINT CK_KB_SmsMessages_Encoding CHECK (Encoding IN ('Gsm7', 'Ucs2')),
    CONSTRAINT CK_KB_SmsMessages_Status CHECK (StatusCode IN ('Pending', 'Submitting', 'Submitted', 'Sent', 'Delivered', 'Failed', 'Undelivered')),
    CONSTRAINT CK_KB_SmsMessages_Segments CHECK (SegmentsEstimated > 0 AND (SegmentsBilled IS NULL OR SegmentsBilled >= 0))
);
GO
CREATE UNIQUE INDEX UX_KB_SmsMessages_Provider ON dbo.KB_SmsMessages (ProviderCode, ProviderMessageId) WHERE ProviderMessageId IS NOT NULL;
CREATE INDEX IX_KB_SmsMessages_Unsettled ON dbo.KB_SmsMessages (SubmittedUtc) WHERE CreditsSettled = 0 AND ProviderMessageId IS NOT NULL;
GO

-- Provider status callbacks, as received (status and error code only; no payloads, no numbers).
CREATE TABLE dbo.KB_SmsDeliveryEvents
(
    TenantId            INT            NOT NULL,
    SmsDeliveryEventId  BIGINT         IDENTITY (1, 1) NOT NULL,
    SmsMessageId        BIGINT         NOT NULL,
    ProviderStatus      VARCHAR (20)   NOT NULL,
    ErrorCode           VARCHAR (20)   NULL,
    ReceivedUtc         DATETIME2 (3)  NOT NULL CONSTRAINT DF_KB_SmsDeliveryEvents_ReceivedUtc DEFAULT SYSUTCDATETIME(),
    CONSTRAINT PK_KB_SmsDeliveryEvents PRIMARY KEY CLUSTERED (TenantId, SmsDeliveryEventId),
    CONSTRAINT FK_KB_SmsDeliveryEvents_Message FOREIGN KEY (TenantId, SmsMessageId) REFERENCES dbo.KB_SmsMessages (TenantId, SmsMessageId)
);
GO

-- At most one automatic top-up in flight per business (SMS.md §7).
CREATE UNIQUE INDEX UX_KB_SmsCreditPurchases_OneAutoPending ON dbo.KB_SmsCreditPurchases (TenantId) WHERE IsAutomatic = 1 AND StatusCode = 'Pending';
GO

-- Existing businesses: settings (all off), the two usual reminder times and the default alert thresholds.
INSERT dbo.KB_SmsSettings (TenantId)
SELECT t.TenantId FROM dbo.KB_Tenants AS t WHERE NOT EXISTS (SELECT 1 FROM dbo.KB_SmsSettings AS s WHERE s.TenantId = t.TenantId);

INSERT dbo.KB_SmsReminderRules (TenantId, LeadMinutes)
SELECT s.TenantId, v.LeadMinutes FROM dbo.KB_SmsSettings AS s CROSS JOIN (VALUES (1440), (120)) AS v (LeadMinutes);

INSERT dbo.KB_SmsBalanceNotifications (TenantId, Threshold, IsArmed)
SELECT s.TenantId, v.Threshold, CASE WHEN w.AvailableCredits > v.Threshold THEN 1 ELSE 0 END
  FROM dbo.KB_SmsSettings AS s
  JOIN dbo.KB_SmsWallets AS w ON w.TenantId = s.TenantId
 CROSS JOIN (VALUES (50), (20), (0)) AS v (Threshold);
GO
