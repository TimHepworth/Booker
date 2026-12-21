/*
0009: Stripe commerce (Phase 10). The business as a Stripe customer of the platform (subscriptions), its Stripe
Connect account (customer payments, direct charges), the webhook inbox, the Checkout sessions customers pay through,
the payments and refunds on appointments, and the platform's invoices to the business. Only Stripe ids, amounts and
states are stored: no card data, and no webhook payloads (objects are fetched again from Stripe before any change,
ADR-016). See docs/DATABASE.md §4.10 and docs/ARCHITECTURE.md §10.
Recovery: new tables only.
*/

-- The business as a customer of the platform, for its subscription (and SMS credits from Phase 11).
CREATE TABLE dbo.KB_StripeCustomers
(
    TenantId          INT            NOT NULL,
    StripeCustomerId  VARCHAR (100)  NOT NULL,
    CreatedUtc        DATETIME2 (0)  NOT NULL CONSTRAINT DF_KB_StripeCustomers_CreatedUtc DEFAULT SYSUTCDATETIME(),
    CONSTRAINT PK_KB_StripeCustomers PRIMARY KEY CLUSTERED (TenantId),
    CONSTRAINT UQ_KB_StripeCustomers_Stripe UNIQUE (StripeCustomerId),
    CONSTRAINT FK_KB_StripeCustomers_Tenant FOREIGN KEY (TenantId) REFERENCES dbo.KB_Tenants (TenantId)
);
GO

-- The business's own Stripe account, which takes its customers' payments (the business is the merchant).
CREATE TABLE dbo.KB_ConnectedStripeAccounts
(
    TenantId              INT            NOT NULL,
    StripeAccountId       VARCHAR (100)  NOT NULL,
    ChargesEnabled        BIT            NOT NULL CONSTRAINT DF_KB_ConnectedStripeAccounts_Charges DEFAULT 0,
    PayoutsEnabled        BIT            NOT NULL CONSTRAINT DF_KB_ConnectedStripeAccounts_Payouts DEFAULT 0,
    DetailsSubmitted      BIT            NOT NULL CONSTRAINT DF_KB_ConnectedStripeAccounts_Details DEFAULT 0,
    CardPaymentsStatus    VARCHAR (20)   NULL,
    DefaultCurrency       CHAR (3)       NULL,
    Country               CHAR (2)       NULL,
    CreatedUtc            DATETIME2 (0)  NOT NULL CONSTRAINT DF_KB_ConnectedStripeAccounts_CreatedUtc DEFAULT SYSUTCDATETIME(),
    UpdatedFromStripeUtc  DATETIME2 (0)  NULL,
    CONSTRAINT PK_KB_ConnectedStripeAccounts PRIMARY KEY CLUSTERED (TenantId),
    CONSTRAINT UQ_KB_ConnectedStripeAccounts_Stripe UNIQUE (StripeAccountId),
    CONSTRAINT FK_KB_ConnectedStripeAccounts_Tenant FOREIGN KEY (TenantId) REFERENCES dbo.KB_Tenants (TenantId)
);
GO

-- Webhook inbox: one row per Stripe event id, so a repeated delivery is a no-op. Processed by a worker with
-- retries; the payload is not kept.
CREATE TABLE dbo.KB_StripeWebhookEvents
(
    StripeWebhookEventId  BIGINT          IDENTITY (1, 1) NOT NULL,
    StripeEventId         VARCHAR (100)   NOT NULL,
    Endpoint              VARCHAR (10)    NOT NULL,
    StripeAccountId       VARCHAR (100)   NULL,
    EventType             VARCHAR (100)   NOT NULL,
    ObjectType            VARCHAR (50)    NULL,
    ObjectId              VARCHAR (100)   NULL,
    EventCreatedUtc       DATETIME2 (0)   NOT NULL,
    ApiVersion            VARCHAR (40)    NULL,
    ReceivedUtc           DATETIME2 (0)   NOT NULL CONSTRAINT DF_KB_StripeWebhookEvents_Received DEFAULT SYSUTCDATETIME(),
    ProcessingStatus      VARCHAR (12)    NOT NULL CONSTRAINT DF_KB_StripeWebhookEvents_Status DEFAULT 'Pending',
    Attempts              INT             NOT NULL CONSTRAINT DF_KB_StripeWebhookEvents_Attempts DEFAULT 0,
    NextAttemptUtc        DATETIME2 (0)   NOT NULL CONSTRAINT DF_KB_StripeWebhookEvents_Next DEFAULT SYSUTCDATETIME(),
    LockedUntilUtc        DATETIME2 (0)   NULL,
    LastError             NVARCHAR (1000) NULL,
    ProcessedUtc          DATETIME2 (0)   NULL,
    CONSTRAINT PK_KB_StripeWebhookEvents PRIMARY KEY CLUSTERED (StripeWebhookEventId),
    CONSTRAINT UQ_KB_StripeWebhookEvents_Event UNIQUE (StripeEventId),
    CONSTRAINT CK_KB_StripeWebhookEvents_Endpoint CHECK (Endpoint IN ('Platform', 'Connect')),
    CONSTRAINT CK_KB_StripeWebhookEvents_Status CHECK (ProcessingStatus IN ('Pending', 'Processing', 'Processed', 'Ignored', 'Failed', 'Dead'))
);
GO

CREATE INDEX IX_KB_StripeWebhookEvents_Due ON dbo.KB_StripeWebhookEvents (ProcessingStatus, NextAttemptUtc)
    WHERE ProcessingStatus IN ('Pending', 'Processing', 'Failed');
GO

-- A Stripe Checkout session a customer pays a deposit or the full price through, on the business's account, while
-- the appointment is held as a temporary reservation.
CREATE TABLE dbo.KB_PaymentCheckouts
(
    TenantId                 INT              NOT NULL,
    PaymentCheckoutId        BIGINT           IDENTITY (1, 1) NOT NULL,
    PublicId                 UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_KB_PaymentCheckouts_PublicId DEFAULT NEWID(),
    AppointmentId            BIGINT           NOT NULL,
    CustomerId               BIGINT           NOT NULL,
    Kind                     VARCHAR (10)     NOT NULL,
    Amount                   DECIMAL (10, 2)  NOT NULL,
    CurrencyCode             CHAR (3)         NOT NULL,
    ApplicationFeeAmount     DECIMAL (10, 2)  NOT NULL CONSTRAINT DF_KB_PaymentCheckouts_Fee DEFAULT 0,
    StripeAccountId          VARCHAR (100)    NOT NULL,
    StripeCheckoutSessionId  VARCHAR (200)    NULL,
    StripePaymentIntentId    VARCHAR (100)    NULL,
    StatusCode               VARCHAR (12)     NOT NULL CONSTRAINT DF_KB_PaymentCheckouts_Status DEFAULT 'Pending',
    ExpiresUtc               DATETIME2 (0)    NOT NULL,
    CreatedUtc               DATETIME2 (0)    NOT NULL CONSTRAINT DF_KB_PaymentCheckouts_CreatedUtc DEFAULT SYSUTCDATETIME(),
    CompletedUtc             DATETIME2 (0)    NULL,
    CONSTRAINT PK_KB_PaymentCheckouts PRIMARY KEY CLUSTERED (TenantId, PaymentCheckoutId),
    CONSTRAINT UQ_KB_PaymentCheckouts_PublicId UNIQUE (PublicId),
    CONSTRAINT FK_KB_PaymentCheckouts_Appointment FOREIGN KEY (TenantId, AppointmentId) REFERENCES dbo.KB_Appointments (TenantId, AppointmentId),
    CONSTRAINT FK_KB_PaymentCheckouts_Customer FOREIGN KEY (TenantId, CustomerId) REFERENCES dbo.KB_Customers (TenantId, CustomerId),
    CONSTRAINT CK_KB_PaymentCheckouts_Kind CHECK (Kind IN ('Deposit', 'Full')),
    CONSTRAINT CK_KB_PaymentCheckouts_Amount CHECK (Amount > 0 AND ApplicationFeeAmount >= 0 AND ApplicationFeeAmount <= Amount),
    CONSTRAINT CK_KB_PaymentCheckouts_Status CHECK (StatusCode IN ('Pending', 'Paid', 'Expired', 'Failed', 'Cancelled', 'Refunded'))
);
GO

CREATE UNIQUE INDEX UX_KB_PaymentCheckouts_Session ON dbo.KB_PaymentCheckouts (StripeCheckoutSessionId) WHERE StripeCheckoutSessionId IS NOT NULL;
GO
CREATE INDEX IX_KB_PaymentCheckouts_Pending ON dbo.KB_PaymentCheckouts (StatusCode, ExpiresUtc) WHERE StatusCode = 'Pending';
GO

-- Money received for an appointment. One row per Stripe PaymentIntent, so a repeated webhook adds nothing.
CREATE TABLE dbo.KB_AppointmentPayments
(
    TenantId               INT              NOT NULL,
    AppointmentPaymentId   BIGINT           IDENTITY (1, 1) NOT NULL,
    AppointmentId          BIGINT           NOT NULL,
    PaymentCheckoutId      BIGINT           NULL,
    Kind                   VARCHAR (10)     NOT NULL,
    Amount                 DECIMAL (10, 2)  NOT NULL,
    RefundedAmount         DECIMAL (10, 2)  NOT NULL CONSTRAINT DF_KB_AppointmentPayments_Refunded DEFAULT 0,
    CurrencyCode           CHAR (3)         NOT NULL,
    ApplicationFeeAmount   DECIMAL (10, 2)  NOT NULL CONSTRAINT DF_KB_AppointmentPayments_Fee DEFAULT 0,
    StripeAccountId        VARCHAR (100)    NOT NULL,
    StripePaymentIntentId  VARCHAR (100)    NOT NULL,
    StatusCode             VARCHAR (20)     NOT NULL CONSTRAINT DF_KB_AppointmentPayments_Status DEFAULT 'Succeeded',
    PaidUtc                DATETIME2 (0)    NOT NULL,
    CONSTRAINT PK_KB_AppointmentPayments PRIMARY KEY CLUSTERED (TenantId, AppointmentPaymentId),
    CONSTRAINT UQ_KB_AppointmentPayments_Intent UNIQUE (StripePaymentIntentId),
    CONSTRAINT FK_KB_AppointmentPayments_Appointment FOREIGN KEY (TenantId, AppointmentId) REFERENCES dbo.KB_Appointments (TenantId, AppointmentId),
    CONSTRAINT FK_KB_AppointmentPayments_Checkout FOREIGN KEY (TenantId, PaymentCheckoutId) REFERENCES dbo.KB_PaymentCheckouts (TenantId, PaymentCheckoutId),
    CONSTRAINT CK_KB_AppointmentPayments_Kind CHECK (Kind IN ('Deposit', 'Full')),
    CONSTRAINT CK_KB_AppointmentPayments_Amount CHECK (Amount > 0 AND RefundedAmount >= 0 AND RefundedAmount <= Amount),
    CONSTRAINT CK_KB_AppointmentPayments_Status CHECK (StatusCode IN ('Succeeded', 'PartiallyRefunded', 'Refunded'))
);
GO

CREATE INDEX IX_KB_AppointmentPayments_Appointment ON dbo.KB_AppointmentPayments (TenantId, AppointmentId);
GO

-- Refunds of a payment, asked for in Booker or made in the Stripe dashboard.
CREATE TABLE dbo.KB_PaymentRefunds
(
    TenantId              INT              NOT NULL,
    PaymentRefundId       BIGINT           IDENTITY (1, 1) NOT NULL,
    AppointmentPaymentId  BIGINT           NOT NULL,
    Amount                DECIMAL (10, 2)  NOT NULL,
    StripeRefundId        VARCHAR (100)    NULL,
    StatusCode            VARCHAR (20)     NOT NULL CONSTRAINT DF_KB_PaymentRefunds_Status DEFAULT 'Pending',
    Reason                NVARCHAR (200)   NULL,
    RequestedByUserId     BIGINT           NULL,
    CreatedUtc            DATETIME2 (0)    NOT NULL CONSTRAINT DF_KB_PaymentRefunds_CreatedUtc DEFAULT SYSUTCDATETIME(),
    UpdatedUtc            DATETIME2 (0)    NULL,
    CONSTRAINT PK_KB_PaymentRefunds PRIMARY KEY CLUSTERED (TenantId, PaymentRefundId),
    CONSTRAINT FK_KB_PaymentRefunds_Payment FOREIGN KEY (TenantId, AppointmentPaymentId) REFERENCES dbo.KB_AppointmentPayments (TenantId, AppointmentPaymentId),
    CONSTRAINT CK_KB_PaymentRefunds_Amount CHECK (Amount > 0),
    CONSTRAINT CK_KB_PaymentRefunds_Status CHECK (StatusCode IN ('Pending', 'Succeeded', 'Failed', 'Canceled', 'RequiresAction'))
);
GO

CREATE UNIQUE INDEX UX_KB_PaymentRefunds_Stripe ON dbo.KB_PaymentRefunds (StripeRefundId) WHERE StripeRefundId IS NOT NULL;
GO

-- The platform's invoices to the business for its subscription (billing history).
CREATE TABLE dbo.KB_BillingInvoices
(
    TenantId           INT              NOT NULL,
    BillingInvoiceId   BIGINT           IDENTITY (1, 1) NOT NULL,
    StripeInvoiceId    VARCHAR (100)    NOT NULL,
    InvoiceNumber      VARCHAR (100)    NULL,
    StatusCode         VARCHAR (20)     NOT NULL,
    AmountDue          DECIMAL (10, 2)  NOT NULL,
    AmountPaid         DECIMAL (10, 2)  NOT NULL,
    CurrencyCode       CHAR (3)         NOT NULL,
    HostedInvoiceUrl   NVARCHAR (500)   NULL,
    InvoicePdfUrl      NVARCHAR (500)   NULL,
    PeriodStartUtc     DATETIME2 (0)    NULL,
    PeriodEndUtc       DATETIME2 (0)    NULL,
    InvoiceCreatedUtc  DATETIME2 (0)    NOT NULL,
    UpdatedUtc         DATETIME2 (0)    NOT NULL CONSTRAINT DF_KB_BillingInvoices_Updated DEFAULT SYSUTCDATETIME(),
    CONSTRAINT PK_KB_BillingInvoices PRIMARY KEY CLUSTERED (TenantId, BillingInvoiceId),
    CONSTRAINT UQ_KB_BillingInvoices_Stripe UNIQUE (StripeInvoiceId),
    CONSTRAINT FK_KB_BillingInvoices_Tenant FOREIGN KEY (TenantId) REFERENCES dbo.KB_Tenants (TenantId),
    CONSTRAINT CK_KB_BillingInvoices_Status CHECK (StatusCode IN ('draft', 'open', 'paid', 'uncollectible', 'void'))
);
GO
