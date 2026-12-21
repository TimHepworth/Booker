/*
0008: Subscription entitlements (Phase 9). Plans, their prices, the features and limits each plan includes,
the business's current subscription, audited per-business exceptions, monthly usage counters and a subscription
history. Plans, prices and features are seed data (seed/007_SubscriptionPlans.sql), never constants in code. A
business without a current subscription row runs on the default plan (IsDefaultForNewTenants), so existing
businesses need no back-fill. See docs/DATABASE.md §4.9, docs/PRICING.md and docs/ARCHITECTURE.md §9.
Recovery: new tables only.
*/

-- Plans ---------------------------------------------------------------------------------------------
CREATE TABLE dbo.KB_SubscriptionPlans
(
    PlanId                  SMALLINT       NOT NULL,
    Code                    VARCHAR (30)   NOT NULL,
    SortOrder               SMALLINT       NOT NULL,
    IsPublic                BIT            NOT NULL CONSTRAINT DF_KB_SubscriptionPlans_IsPublic DEFAULT 1,
    IsRecommended           BIT            NOT NULL CONSTRAINT DF_KB_SubscriptionPlans_IsRecommended DEFAULT 0,
    IsDefaultForNewTenants  BIT            NOT NULL CONSTRAINT DF_KB_SubscriptionPlans_IsDefault DEFAULT 0,
    IsActive                BIT            NOT NULL CONSTRAINT DF_KB_SubscriptionPlans_IsActive DEFAULT 1,
    CONSTRAINT PK_KB_SubscriptionPlans PRIMARY KEY CLUSTERED (PlanId),
    CONSTRAINT UQ_KB_SubscriptionPlans_Code UNIQUE (Code)
);
GO

-- Exactly one plan is given to new businesses (and to businesses whose subscription has lapsed).
CREATE UNIQUE INDEX UX_KB_SubscriptionPlans_Default ON dbo.KB_SubscriptionPlans (IsDefaultForNewTenants) WHERE IsDefaultForNewTenants = 1;
GO

CREATE TABLE dbo.KB_SubscriptionPlanPrices
(
    PlanPriceId      INT             IDENTITY (1, 1) NOT NULL,
    PlanId           SMALLINT        NOT NULL,
    CurrencyCode     CHAR (3)        NOT NULL,
    BillingInterval  VARCHAR (5)     NOT NULL,
    Amount           DECIMAL (10, 2) NOT NULL,
    StripeProductId  VARCHAR (100)   NULL,
    StripePriceId    VARCHAR (100)   NULL,
    IsActive         BIT             NOT NULL CONSTRAINT DF_KB_SubscriptionPlanPrices_IsActive DEFAULT 1,
    IsLegacy         BIT             NOT NULL CONSTRAINT DF_KB_SubscriptionPlanPrices_IsLegacy DEFAULT 0,
    ValidFromUtc     DATETIME2 (0)   NOT NULL CONSTRAINT DF_KB_SubscriptionPlanPrices_ValidFrom DEFAULT SYSUTCDATETIME(),
    CONSTRAINT PK_KB_SubscriptionPlanPrices PRIMARY KEY CLUSTERED (PlanPriceId),
    CONSTRAINT FK_KB_SubscriptionPlanPrices_Plan FOREIGN KEY (PlanId) REFERENCES dbo.KB_SubscriptionPlans (PlanId),
    CONSTRAINT CK_KB_SubscriptionPlanPrices_Interval CHECK (BillingInterval IN ('Month', 'Year')),
    CONSTRAINT CK_KB_SubscriptionPlanPrices_Amount CHECK (Amount >= 0)
);
GO

CREATE UNIQUE INDEX UX_KB_SubscriptionPlanPrices_Stripe ON dbo.KB_SubscriptionPlanPrices (StripePriceId) WHERE StripePriceId IS NOT NULL;
GO

-- Only one active list price per plan, currency and interval; older prices stay for existing subscribers.
CREATE UNIQUE INDEX UX_KB_SubscriptionPlanPrices_Active ON dbo.KB_SubscriptionPlanPrices (PlanId, CurrencyCode, BillingInterval) WHERE IsActive = 1;
GO

-- Features ------------------------------------------------------------------------------------------
-- A feature is either on or off (Boolean) or a limit (Limit, NULL = unlimited, subject to fair use).
CREATE TABLE dbo.KB_SubscriptionFeatures
(
    FeatureKey          VARCHAR (50)  NOT NULL,
    ValueType           VARCHAR (10)  NOT NULL,
    SortOrder           SMALLINT      NOT NULL,
    IsVisibleOnPricing  BIT           NOT NULL CONSTRAINT DF_KB_SubscriptionFeatures_Visible DEFAULT 1,
    CONSTRAINT PK_KB_SubscriptionFeatures PRIMARY KEY CLUSTERED (FeatureKey),
    CONSTRAINT CK_KB_SubscriptionFeatures_Type CHECK (ValueType IN ('Boolean', 'Limit'))
);
GO

CREATE TABLE dbo.KB_SubscriptionPlanFeatures
(
    PlanId      SMALLINT      NOT NULL,
    FeatureKey  VARCHAR (50)  NOT NULL,
    BoolValue   BIT           NULL,
    LimitValue  INT           NULL,
    CONSTRAINT PK_KB_SubscriptionPlanFeatures PRIMARY KEY CLUSTERED (PlanId, FeatureKey),
    CONSTRAINT FK_KB_SubscriptionPlanFeatures_Plan FOREIGN KEY (PlanId) REFERENCES dbo.KB_SubscriptionPlans (PlanId),
    CONSTRAINT FK_KB_SubscriptionPlanFeatures_Feature FOREIGN KEY (FeatureKey) REFERENCES dbo.KB_SubscriptionFeatures (FeatureKey),
    CONSTRAINT CK_KB_SubscriptionPlanFeatures_Limit CHECK (LimitValue IS NULL OR LimitValue >= 0)
);
GO

-- Subscriptions -------------------------------------------------------------------------------------
-- One current row per business; earlier rows are history. Stripe columns are filled in Phase 10.
CREATE TABLE dbo.KB_TenantSubscriptions
(
    TenantSubscriptionId       INT            IDENTITY (1, 1) NOT NULL,
    TenantId                   INT            NOT NULL,
    PlanId                     SMALLINT       NOT NULL,
    PlanPriceId                INT            NULL,
    StatusCode                 VARCHAR (20)   NOT NULL,
    IsCurrent                  BIT            NOT NULL CONSTRAINT DF_KB_TenantSubscriptions_IsCurrent DEFAULT 1,
    StripeCustomerId           VARCHAR (100)  NULL,
    StripeSubscriptionId       VARCHAR (100)  NULL,
    CurrentPeriodStartUtc      DATETIME2 (0)  NOT NULL CONSTRAINT DF_KB_TenantSubscriptions_PeriodStart DEFAULT SYSUTCDATETIME(),
    CurrentPeriodEndUtc        DATETIME2 (0)  NULL,
    CancelAtPeriodEnd          BIT            NOT NULL CONSTRAINT DF_KB_TenantSubscriptions_CancelAtEnd DEFAULT 0,
    GraceEndsUtc               DATETIME2 (0)  NULL,
    LastStripeEventCreatedUtc  DATETIME2 (0)  NULL,
    CreatedUtc                 DATETIME2 (0)  NOT NULL CONSTRAINT DF_KB_TenantSubscriptions_CreatedUtc DEFAULT SYSUTCDATETIME(),
    ModifiedUtc                DATETIME2 (0)  NULL,
    RowVersion                 ROWVERSION     NOT NULL,
    CONSTRAINT PK_KB_TenantSubscriptions PRIMARY KEY CLUSTERED (TenantSubscriptionId),
    CONSTRAINT FK_KB_TenantSubscriptions_Tenant FOREIGN KEY (TenantId) REFERENCES dbo.KB_Tenants (TenantId),
    CONSTRAINT FK_KB_TenantSubscriptions_Plan FOREIGN KEY (PlanId) REFERENCES dbo.KB_SubscriptionPlans (PlanId),
    CONSTRAINT FK_KB_TenantSubscriptions_Price FOREIGN KEY (PlanPriceId) REFERENCES dbo.KB_SubscriptionPlanPrices (PlanPriceId),
    CONSTRAINT CK_KB_TenantSubscriptions_Status CHECK (StatusCode IN ('Active', 'Trialing', 'PastDue', 'GracePeriod', 'Canceled', 'Incomplete'))
);
GO

CREATE UNIQUE INDEX UX_KB_TenantSubscriptions_Current ON dbo.KB_TenantSubscriptions (TenantId) WHERE IsCurrent = 1;
GO

CREATE UNIQUE INDEX UX_KB_TenantSubscriptions_Stripe ON dbo.KB_TenantSubscriptions (StripeSubscriptionId) WHERE StripeSubscriptionId IS NOT NULL;
GO

-- Audited exceptions for one business (grandfathering, support goodwill). A row replaces the plan's value for that
-- feature until it expires; LimitValue NULL on a limit means unlimited.
CREATE TABLE dbo.KB_TenantEntitlementOverrides
(
    TenantId         INT             NOT NULL,
    FeatureKey       VARCHAR (50)    NOT NULL,
    BoolValue        BIT             NULL,
    LimitValue       INT             NULL,
    Reason           NVARCHAR (500)  NOT NULL,
    ExpiresUtc       DATETIME2 (0)   NULL,
    CreatedByUserId  BIGINT          NULL,
    CreatedUtc       DATETIME2 (0)   NOT NULL CONSTRAINT DF_KB_TenantEntitlementOverrides_CreatedUtc DEFAULT SYSUTCDATETIME(),
    CONSTRAINT PK_KB_TenantEntitlementOverrides PRIMARY KEY CLUSTERED (TenantId, FeatureKey),
    CONSTRAINT FK_KB_TenantEntitlementOverrides_Tenant FOREIGN KEY (TenantId) REFERENCES dbo.KB_Tenants (TenantId),
    CONSTRAINT FK_KB_TenantEntitlementOverrides_Feature FOREIGN KEY (FeatureKey) REFERENCES dbo.KB_SubscriptionFeatures (FeatureKey),
    CONSTRAINT CK_KB_TenantEntitlementOverrides_Limit CHECK (LimitValue IS NULL OR LimitValue >= 0)
);
GO

-- Usage per business, feature and month (the first local date of the month in the business's time zone). The row
-- is locked while a booking consumes it, in the booking's own transaction (PRICING §4).
CREATE TABLE dbo.KB_SubscriptionUsage
(
    TenantId              INT            NOT NULL,
    FeatureKey            VARCHAR (50)   NOT NULL,
    PeriodStartLocalDate  DATE           NOT NULL,
    UsedCount             INT            NOT NULL CONSTRAINT DF_KB_SubscriptionUsage_Used DEFAULT 0,
    ModifiedUtc           DATETIME2 (0)  NOT NULL CONSTRAINT DF_KB_SubscriptionUsage_Modified DEFAULT SYSUTCDATETIME(),
    RowVersion            ROWVERSION     NOT NULL,
    CONSTRAINT PK_KB_SubscriptionUsage PRIMARY KEY CLUSTERED (TenantId, FeatureKey, PeriodStartLocalDate),
    CONSTRAINT FK_KB_SubscriptionUsage_Tenant FOREIGN KEY (TenantId) REFERENCES dbo.KB_Tenants (TenantId),
    CONSTRAINT FK_KB_SubscriptionUsage_Feature FOREIGN KEY (FeatureKey) REFERENCES dbo.KB_SubscriptionFeatures (FeatureKey),
    CONSTRAINT CK_KB_SubscriptionUsage_Used CHECK (UsedCount >= 0),
    CONSTRAINT CK_KB_SubscriptionUsage_Period CHECK (DAY (PeriodStartLocalDate) = 1)
);
GO

-- History of plan changes, for the billing page and audits.
CREATE TABLE dbo.KB_SubscriptionEvents
(
    SubscriptionEventId  BIGINT          IDENTITY (1, 1) NOT NULL,
    TenantId             INT             NOT NULL,
    EventType            VARCHAR (40)    NOT NULL,
    FromPlanId           SMALLINT        NULL,
    ToPlanId             SMALLINT        NULL,
    StripeEventId        VARCHAR (100)   NULL,
    Detail               NVARCHAR (500)  NULL,
    ActorUserId          BIGINT          NULL,
    CreatedUtc           DATETIME2 (0)   NOT NULL CONSTRAINT DF_KB_SubscriptionEvents_CreatedUtc DEFAULT SYSUTCDATETIME(),
    CONSTRAINT PK_KB_SubscriptionEvents PRIMARY KEY CLUSTERED (TenantId, SubscriptionEventId),
    CONSTRAINT FK_KB_SubscriptionEvents_Tenant FOREIGN KEY (TenantId) REFERENCES dbo.KB_Tenants (TenantId),
    CONSTRAINT FK_KB_SubscriptionEvents_From FOREIGN KEY (FromPlanId) REFERENCES dbo.KB_SubscriptionPlans (PlanId),
    CONSTRAINT FK_KB_SubscriptionEvents_To FOREIGN KEY (ToPlanId) REFERENCES dbo.KB_SubscriptionPlans (PlanId)
);
GO

CREATE UNIQUE INDEX UX_KB_SubscriptionEvents_Stripe ON dbo.KB_SubscriptionEvents (StripeEventId) WHERE StripeEventId IS NOT NULL;
GO
