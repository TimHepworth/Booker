/*
0010: SMS credit wallet (Phase 11). Credit packages and their prices per currency (platform configuration), one
wallet per business with an append-only ledger, credit purchases through Stripe Checkout, and reservations that
hold credits while a message is being sent (Phase 12). Balances change only inside KB_SP_SmsWallet_* and
KB_SP_SmsCreditPurchase_* procedures, under a lock on the wallet row. See docs/SMS.md §2–§3 and DATABASE.md §4.11.
Recovery: new tables only; existing businesses get an empty wallet.
*/

CREATE TABLE dbo.KB_SmsCreditPackages
(
    SmsCreditPackageId  SMALLINT       IDENTITY (1, 1) NOT NULL,
    Code                VARCHAR (30)   NOT NULL,
    Credits             INT            NOT NULL,
    SortOrder           SMALLINT       NOT NULL,
    IsVisible           BIT            NOT NULL CONSTRAINT DF_KB_SmsCreditPackages_Visible DEFAULT 1,
    IsAvailable         BIT            NOT NULL CONSTRAINT DF_KB_SmsCreditPackages_Available DEFAULT 1,
    IsRecommended       BIT            NOT NULL CONSTRAINT DF_KB_SmsCreditPackages_Recommended DEFAULT 0,
    CreatedUtc          DATETIME2 (0)  NOT NULL CONSTRAINT DF_KB_SmsCreditPackages_CreatedUtc DEFAULT SYSUTCDATETIME(),
    CONSTRAINT PK_KB_SmsCreditPackages PRIMARY KEY CLUSTERED (SmsCreditPackageId),
    CONSTRAINT UQ_KB_SmsCreditPackages_Code UNIQUE (Code),
    CONSTRAINT CK_KB_SmsCreditPackages_Credits CHECK (Credits > 0)
);
GO

-- Quantity discounts are the prices themselves: each package has its own one-time Stripe price per currency.
CREATE TABLE dbo.KB_SmsCreditPackagePrices
(
    SmsCreditPackagePriceId  INT              IDENTITY (1, 1) NOT NULL,
    SmsCreditPackageId       SMALLINT         NOT NULL,
    CurrencyCode             CHAR (3)         NOT NULL,
    Amount                   DECIMAL (10, 2)  NOT NULL,
    StripeProductId          VARCHAR (100)    NULL,
    StripePriceId            VARCHAR (100)    NULL,
    IsActive                 BIT              NOT NULL CONSTRAINT DF_KB_SmsCreditPackagePrices_Active DEFAULT 1,
    CreatedUtc               DATETIME2 (0)    NOT NULL CONSTRAINT DF_KB_SmsCreditPackagePrices_CreatedUtc DEFAULT SYSUTCDATETIME(),
    CONSTRAINT PK_KB_SmsCreditPackagePrices PRIMARY KEY CLUSTERED (SmsCreditPackagePriceId),
    CONSTRAINT FK_KB_SmsCreditPackagePrices_Package FOREIGN KEY (SmsCreditPackageId) REFERENCES dbo.KB_SmsCreditPackages (SmsCreditPackageId),
    CONSTRAINT CK_KB_SmsCreditPackagePrices_Amount CHECK (Amount > 0)
);
GO

CREATE UNIQUE INDEX UX_KB_SmsCreditPackagePrices_Active ON dbo.KB_SmsCreditPackagePrices (SmsCreditPackageId, CurrencyCode) WHERE IsActive = 1;
GO

CREATE UNIQUE INDEX UX_KB_SmsCreditPackagePrices_Stripe ON dbo.KB_SmsCreditPackagePrices (StripePriceId) WHERE StripePriceId IS NOT NULL;
GO

-- One wallet per business. Credits never expire and survive any plan change (spec §25).
CREATE TABLE dbo.KB_SmsWallets
(
    TenantId           INT            NOT NULL,
    AvailableCredits   INT            NOT NULL CONSTRAINT DF_KB_SmsWallets_Available DEFAULT 0,
    ReservedCredits    INT            NOT NULL CONSTRAINT DF_KB_SmsWallets_Reserved DEFAULT 0,
    LifetimePurchased  INT            NOT NULL CONSTRAINT DF_KB_SmsWallets_Purchased DEFAULT 0,
    LifetimeConsumed   INT            NOT NULL CONSTRAINT DF_KB_SmsWallets_Consumed DEFAULT 0,
    CreatedUtc         DATETIME2 (0)  NOT NULL CONSTRAINT DF_KB_SmsWallets_CreatedUtc DEFAULT SYSUTCDATETIME(),
    ModifiedUtc        DATETIME2 (0)  NULL,
    RowVersion         ROWVERSION     NOT NULL,
    CONSTRAINT PK_KB_SmsWallets PRIMARY KEY CLUSTERED (TenantId),
    CONSTRAINT FK_KB_SmsWallets_Tenant FOREIGN KEY (TenantId) REFERENCES dbo.KB_Tenants (TenantId),
    CONSTRAINT CK_KB_SmsWallets_Available CHECK (AvailableCredits >= 0),
    CONSTRAINT CK_KB_SmsWallets_Reserved CHECK (ReservedCredits >= 0)
);
GO

INSERT dbo.KB_SmsWallets (TenantId) SELECT t.TenantId FROM dbo.KB_Tenants AS t WHERE NOT EXISTS (SELECT 1 FROM dbo.KB_SmsWallets AS w WHERE w.TenantId = t.TenantId);
GO

-- The ledger: every change to a wallet, with the balances after it. Append-only (trigger below); one entry per
-- idempotency key, so a repeated operation finds its first result instead of applying twice.
CREATE TABLE dbo.KB_SmsCreditTransactions
(
    TenantId                INT             NOT NULL,
    SmsCreditTransactionId  BIGINT          IDENTITY (1, 1) NOT NULL,
    Kind                    VARCHAR (30)    NOT NULL,
    AvailableDelta          INT             NOT NULL,
    ReservedDelta           INT             NOT NULL,
    AvailableAfter          INT             NOT NULL,
    ReservedAfter           INT             NOT NULL,
    IdempotencyKey          VARCHAR (150)   NOT NULL,
    Reference               VARCHAR (100)   NULL,
    ActorUserId             BIGINT          NULL,
    Note                    NVARCHAR (400)  NULL,
    CreatedUtc              DATETIME2 (3)   NOT NULL CONSTRAINT DF_KB_SmsCreditTransactions_CreatedUtc DEFAULT SYSUTCDATETIME(),
    CONSTRAINT PK_KB_SmsCreditTransactions PRIMARY KEY CLUSTERED (TenantId, SmsCreditTransactionId),
    CONSTRAINT UQ_KB_SmsCreditTransactions_Key UNIQUE (TenantId, IdempotencyKey),
    CONSTRAINT FK_KB_SmsCreditTransactions_Wallet FOREIGN KEY (TenantId) REFERENCES dbo.KB_SmsWallets (TenantId),
    CONSTRAINT CK_KB_SmsCreditTransactions_Kind CHECK (Kind IN ('Purchase', 'Reserve', 'Consume', 'Release', 'UsageCorrection',
        'RefundAdjustment', 'AdminAdjustment', 'AutoTopUp', 'ProviderVarianceAbsorbed')),
    CONSTRAINT CK_KB_SmsCreditTransactions_After CHECK (AvailableAfter >= 0 AND ReservedAfter >= 0)
);
GO

CREATE TRIGGER dbo.KB_TR_SmsCreditTransactions_AppendOnly ON dbo.KB_SmsCreditTransactions
AFTER UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    THROW 50410, N'SmsLedgerImmutable', 1;
END
GO

CREATE TABLE dbo.KB_SmsCreditPurchases
(
    TenantId                 INT              NOT NULL,
    SmsCreditPurchaseId      BIGINT           IDENTITY (1, 1) NOT NULL,
    SmsCreditPackageId       SMALLINT         NOT NULL,
    SmsCreditPackagePriceId  INT              NOT NULL,
    Credits                  INT              NOT NULL,
    Amount                   DECIMAL (10, 2)  NOT NULL,
    CurrencyCode             CHAR (3)         NOT NULL,
    StripePriceId            VARCHAR (100)    NOT NULL,
    StripeCheckoutSessionId  VARCHAR (200)    NULL,
    StripePaymentIntentId    VARCHAR (100)    NULL,
    StatusCode               VARCHAR (20)     NOT NULL CONSTRAINT DF_KB_SmsCreditPurchases_Status DEFAULT 'Pending',
    IsAutomatic              BIT              NOT NULL CONSTRAINT DF_KB_SmsCreditPurchases_Automatic DEFAULT 0,
    RequestedByUserId        BIGINT           NULL,
    RefundedAmount           DECIMAL (10, 2)  NOT NULL CONSTRAINT DF_KB_SmsCreditPurchases_Refunded DEFAULT 0,
    CreditsRemoved           INT              NOT NULL CONSTRAINT DF_KB_SmsCreditPurchases_Removed DEFAULT 0,
    RefundShortfall          INT              NOT NULL CONSTRAINT DF_KB_SmsCreditPurchases_Shortfall DEFAULT 0,
    CreatedUtc               DATETIME2 (0)    NOT NULL CONSTRAINT DF_KB_SmsCreditPurchases_CreatedUtc DEFAULT SYSUTCDATETIME(),
    CreditedUtc              DATETIME2 (0)    NULL,
    CONSTRAINT PK_KB_SmsCreditPurchases PRIMARY KEY CLUSTERED (TenantId, SmsCreditPurchaseId),
    CONSTRAINT FK_KB_SmsCreditPurchases_Wallet FOREIGN KEY (TenantId) REFERENCES dbo.KB_SmsWallets (TenantId),
    CONSTRAINT FK_KB_SmsCreditPurchases_Package FOREIGN KEY (SmsCreditPackageId) REFERENCES dbo.KB_SmsCreditPackages (SmsCreditPackageId),
    CONSTRAINT FK_KB_SmsCreditPurchases_Price FOREIGN KEY (SmsCreditPackagePriceId) REFERENCES dbo.KB_SmsCreditPackagePrices (SmsCreditPackagePriceId),
    CONSTRAINT CK_KB_SmsCreditPurchases_Status CHECK (StatusCode IN ('Pending', 'Paid', 'Expired', 'PartiallyRefunded', 'Refunded')),
    CONSTRAINT CK_KB_SmsCreditPurchases_Amounts CHECK (Credits > 0 AND Amount > 0 AND RefundedAmount >= 0 AND RefundedAmount <= Amount
        AND CreditsRemoved >= 0 AND RefundShortfall >= 0 AND CreditsRemoved + RefundShortfall <= Credits)
);
GO

CREATE UNIQUE INDEX UX_KB_SmsCreditPurchases_Session ON dbo.KB_SmsCreditPurchases (StripeCheckoutSessionId) WHERE StripeCheckoutSessionId IS NOT NULL;
GO

CREATE UNIQUE INDEX UX_KB_SmsCreditPurchases_Intent ON dbo.KB_SmsCreditPurchases (StripePaymentIntentId) WHERE StripePaymentIntentId IS NOT NULL;
GO

-- Credits held for one message (Reference = the message, Phase 12) until it is sent or given up.
CREATE TABLE dbo.KB_SmsCreditReservations
(
    TenantId                 INT            NOT NULL,
    SmsCreditReservationId   BIGINT         IDENTITY (1, 1) NOT NULL,
    Reference                VARCHAR (100)  NOT NULL,
    CreditsReserved          INT            NOT NULL,
    CreditsConsumed          INT            NOT NULL CONSTRAINT DF_KB_SmsCreditReservations_Consumed DEFAULT 0,
    StatusCode               VARCHAR (20)   NOT NULL CONSTRAINT DF_KB_SmsCreditReservations_Status DEFAULT 'Active',
    BilledCredits            INT            NULL,
    ExpiresUtc               DATETIME2 (0)  NOT NULL,
    CreatedUtc               DATETIME2 (0)  NOT NULL CONSTRAINT DF_KB_SmsCreditReservations_CreatedUtc DEFAULT SYSUTCDATETIME(),
    SettledUtc               DATETIME2 (0)  NULL,
    CONSTRAINT PK_KB_SmsCreditReservations PRIMARY KEY CLUSTERED (TenantId, SmsCreditReservationId),
    CONSTRAINT UQ_KB_SmsCreditReservations_Reference UNIQUE (TenantId, Reference),
    CONSTRAINT FK_KB_SmsCreditReservations_Wallet FOREIGN KEY (TenantId) REFERENCES dbo.KB_SmsWallets (TenantId),
    CONSTRAINT CK_KB_SmsCreditReservations_Status CHECK (StatusCode IN ('Active', 'Consumed', 'Released')),
    CONSTRAINT CK_KB_SmsCreditReservations_Credits CHECK (CreditsReserved > 0 AND CreditsConsumed >= 0)
);
GO

CREATE INDEX IX_KB_SmsCreditReservations_Expiry ON dbo.KB_SmsCreditReservations (ExpiresUtc) WHERE StatusCode = 'Active';
GO
