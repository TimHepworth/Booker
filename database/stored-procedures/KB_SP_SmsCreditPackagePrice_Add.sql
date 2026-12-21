CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsCreditPackagePrice_Add
    @Code             VARCHAR (30),
    @CurrencyCode     CHAR (3),
    @Amount           DECIMAL (10, 2),
    @StripePriceId    VARCHAR (100),
    @StripeProductId  VARCHAR (100) = NULL,
    @ActorUserId      BIGINT
AS
/*  Purpose : A new price for an SMS package in one currency (spec §25: each package has its own Stripe one-time
              price; prices are not hard-coded). The Stripe price is created in the Stripe dashboard first. The
              previous price is kept, inactive, for the purchases that used it. Audited.
    Tenancy : Platform (administrators only).
    Errors  : 50404 package not found; 50400 Admin.PriceInvalid; 50409 Stripe price already used.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @PackageId SMALLINT = (SELECT SmsCreditPackageId FROM dbo.KB_SmsCreditPackages WHERE Code = @Code);
    IF @PackageId IS NULL
        THROW 50404, N'SMS package not found.', 1;
    IF @Amount IS NULL OR @Amount <= 0 OR UPPER(@CurrencyCode) NOT IN ('GBP', 'EUR')
       OR NULLIF(LTRIM(RTRIM(@StripePriceId)), '') IS NULL OR @StripePriceId NOT LIKE 'price[_]%'
        THROW 50400, N'Admin.PriceInvalid', 1;

    BEGIN TRAN;
    IF EXISTS (SELECT 1 FROM dbo.KB_SmsCreditPackagePrices WITH (UPDLOCK, HOLDLOCK) WHERE StripePriceId = @StripePriceId)
        THROW 50409, N'Stripe price already used.', 1;

    DECLARE @Previous NVARCHAR (200) = (SELECT Amount AS amount, StripePriceId AS stripePriceId FROM dbo.KB_SmsCreditPackagePrices WITH (UPDLOCK, HOLDLOCK)
                                         WHERE SmsCreditPackageId = @PackageId AND CurrencyCode = UPPER(@CurrencyCode) AND IsActive = 1
                                           FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
    UPDATE dbo.KB_SmsCreditPackagePrices SET IsActive = 0
     WHERE SmsCreditPackageId = @PackageId AND CurrencyCode = UPPER(@CurrencyCode) AND IsActive = 1;
    INSERT dbo.KB_SmsCreditPackagePrices (SmsCreditPackageId, CurrencyCode, Amount, StripeProductId, StripePriceId)
    VALUES (@PackageId, UPPER(@CurrencyCode), @Amount, @StripeProductId, @StripePriceId);

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId, DetailsJson)
    VALUES (NULL, @ActorUserId, 'PlatformAdmin', 'SmsPackage.PriceAdded', 'SmsCreditPackage', @Code,
            (SELECT UPPER(@CurrencyCode) AS currency, @Amount AS amount, @StripePriceId AS stripePriceId, JSON_QUERY(@Previous) AS previous
               FOR JSON PATH, WITHOUT_ARRAY_WRAPPER));
    COMMIT;
END
