CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsAutoTopUp_Begin
    @BatchSize     INT = 20,
    @OnlyTenantId  INT = NULL
AS
/*  Purpose : Starts the automatic top-ups that are due (spec §29): businesses with it switched on and not paused,
              a saved card, a balance below their threshold and no automatic purchase in flight (a filtered unique
              index allows only one). The month's count and spending (calendar month, UTC, refunds included) must
              stay within the limits; otherwise nothing is bought until next month. Each started top-up is a Pending
              purchase; the caller charges it off-session.
              @OnlyTenantId limits the pass to one business (tests, support); NULL means all.
    Tenancy : Platform job; every row keeps its TenantId.
    Result  : TenantId, SmsCreditPurchaseId, Credits, Amount, CurrencyCode, StripeCustomerId, StripePaymentMethodId.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @MonthStart DATETIME2 (0) = DATEFROMPARTS(YEAR(SYSUTCDATETIME()), MONTH(SYSUTCDATETIME()), 1);
    DECLARE @Due TABLE (Seq INT IDENTITY (1, 1) PRIMARY KEY, TenantId INT NOT NULL);
    DECLARE @Started TABLE (TenantId INT, SmsCreditPurchaseId BIGINT, Credits INT, Amount DECIMAL (10, 2), CurrencyCode CHAR (3),
                            StripeCustomerId VARCHAR (100), StripePaymentMethodId VARCHAR (100));

    INSERT @Due (TenantId)
    SELECT TOP (CASE WHEN @BatchSize BETWEEN 1 AND 200 THEN @BatchSize ELSE 20 END) s.TenantId
      FROM dbo.KB_SmsSettings AS s
      JOIN dbo.KB_SmsWallets AS w ON w.TenantId = s.TenantId
     WHERE s.AutoTopUpEnabled = 1 AND s.AutoTopUpPausedReason IS NULL AND s.StripePaymentMethodId IS NOT NULL
       AND (@OnlyTenantId IS NULL OR s.TenantId = @OnlyTenantId)
       AND w.AvailableCredits < s.AutoTopUpThreshold
       AND NOT EXISTS (SELECT 1 FROM dbo.KB_SmsCreditPurchases AS p WHERE p.TenantId = s.TenantId AND p.IsAutomatic = 1 AND p.StatusCode = 'Pending');

    DECLARE @i INT = 1, @n INT = (SELECT COUNT(*) FROM @Due), @TenantId INT;
    DECLARE @Package VARCHAR (30), @Limit DECIMAL (10, 2), @Max TINYINT, @Pm VARCHAR (100), @Currency CHAR (3), @Customer VARCHAR (100);
    DECLARE @Count INT, @Spent DECIMAL (10, 2);
    DECLARE @PackageId SMALLINT, @PriceId INT, @Credits INT, @Amount DECIMAL (10, 2), @StripePriceId VARCHAR (100);
    WHILE @i <= @n
    BEGIN
        SELECT @TenantId = TenantId FROM @Due WHERE Seq = @i;
        -- A SELECT that finds no row keeps the previous business's values: start every business from nothing.
        SELECT @Package = NULL, @Limit = NULL, @Max = NULL, @Pm = NULL, @Currency = NULL, @Customer = NULL, @Count = NULL, @Spent = NULL,
               @PackageId = NULL, @PriceId = NULL, @Credits = NULL, @Amount = NULL, @StripePriceId = NULL;
        BEGIN TRY
            BEGIN TRAN;
            SELECT @Package = s.AutoTopUpPackageCode, @Limit = s.AutoTopUpMonthlyLimit, @Max = s.AutoTopUpMaxPerMonth, @Pm = s.StripePaymentMethodId,
                   @Currency = t.CurrencyCode, @Customer = c.StripeCustomerId
              FROM dbo.KB_SmsSettings AS s WITH (UPDLOCK, HOLDLOCK)
              JOIN dbo.KB_Tenants AS t ON t.TenantId = s.TenantId
              LEFT JOIN dbo.KB_StripeCustomers AS c ON c.TenantId = s.TenantId
             WHERE s.TenantId = @TenantId AND s.AutoTopUpEnabled = 1 AND s.AutoTopUpPausedReason IS NULL;

            SELECT @Count = COUNT(*), @Spent = ISNULL(SUM(Amount), 0)
              FROM dbo.KB_SmsCreditPurchases WITH (UPDLOCK, HOLDLOCK)
             WHERE TenantId = @TenantId AND IsAutomatic = 1 AND CreatedUtc >= @MonthStart AND StatusCode IN ('Pending', 'Paid', 'PartiallyRefunded', 'Refunded');

            SELECT @PackageId = p.SmsCreditPackageId, @PriceId = x.SmsCreditPackagePriceId, @Credits = p.Credits, @Amount = x.Amount, @StripePriceId = x.StripePriceId
              FROM dbo.KB_SmsCreditPackages AS p
              JOIN dbo.KB_SmsCreditPackagePrices AS x ON x.SmsCreditPackageId = p.SmsCreditPackageId AND x.IsActive = 1 AND x.CurrencyCode = @Currency
             WHERE p.Code = @Package AND p.IsAvailable = 1;

            IF @Customer IS NOT NULL AND @Pm IS NOT NULL AND @Amount IS NOT NULL AND @Count < @Max AND @Spent + @Amount <= @Limit
            BEGIN
                INSERT dbo.KB_SmsCreditPurchases (TenantId, SmsCreditPackageId, SmsCreditPackagePriceId, Credits, Amount, CurrencyCode, StripePriceId, IsAutomatic)
                VALUES (@TenantId, @PackageId, @PriceId, @Credits, @Amount, @Currency, @StripePriceId, 1);
                INSERT @Started VALUES (@TenantId, SCOPE_IDENTITY(), @Credits, @Amount, @Currency, @Customer, @Pm);
            END
            COMMIT;
        END TRY
        BEGIN CATCH
            IF @@TRANCOUNT > 0 ROLLBACK;
            -- Another worker started this business's top-up at the same moment (one in flight at most): skip it.
            IF ERROR_NUMBER() NOT IN (2601, 2627)
                THROW;
        END CATCH
        SET @i += 1;
    END

    SELECT TenantId, SmsCreditPurchaseId, Credits, Amount, CurrencyCode, StripeCustomerId, StripePaymentMethodId FROM @Started;
END
