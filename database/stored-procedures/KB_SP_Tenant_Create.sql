CREATE OR ALTER PROCEDURE dbo.KB_SP_Tenant_Create
    @ActorUserId     BIGINT,
    @Slug            VARCHAR (80),
    @DisplayName     NVARCHAR (200),
    @TimeZoneId      VARCHAR (64),
    @DefaultCulture  VARCHAR (10),
    @CurrencyCode    CHAR (3),
    @TenantId        INT               OUTPUT,
    @PublicId        UNIQUEIDENTIFIER  OUTPUT
AS
/*  Purpose : Register a business. Creates the tenant, makes the actor its BusinessOwner,
              makes it the actor's current business, starts it on the default plan and writes an audit
              entry, atomically.
    Errors  : 50404 actor not found; 50400 SlugUnavailable.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_Users WHERE UserId = @ActorUserId)
        THROW 50404, N'User not found.', 1;

    DECLARE @OwnerRoleId SMALLINT = (SELECT RoleId FROM dbo.KB_Roles WHERE Code = 'BusinessOwner');
    DECLARE @Ids TABLE (TenantId INT, PublicId UNIQUEIDENTIFIER);

    BEGIN TRY
        BEGIN TRAN;

        IF EXISTS (SELECT 1 FROM dbo.KB_Tenants WITH (UPDLOCK, HOLDLOCK) WHERE Slug = @Slug)
            THROW 50400, N'SlugUnavailable', 1;

        INSERT dbo.KB_Tenants (Slug, DisplayName, TimeZoneId, DefaultCulture, CurrencyCode, CreatedByUserId)
        OUTPUT inserted.TenantId, inserted.PublicId INTO @Ids
        VALUES (@Slug, @DisplayName, @TimeZoneId, @DefaultCulture, @CurrencyCode, @ActorUserId);

        SELECT @TenantId = TenantId, @PublicId = PublicId FROM @Ids;

        INSERT dbo.KB_TenantUsers (TenantId, UserId, RoleId, CreatedByUserId)
        VALUES (@TenantId, @ActorUserId, @OwnerRoleId, @ActorUserId);

        UPDATE dbo.KB_UserPreferences SET LastTenantId = @TenantId, ModifiedUtc = SYSUTCDATETIME() WHERE UserId = @ActorUserId;
        IF @@ROWCOUNT = 0
            INSERT dbo.KB_UserPreferences (UserId, LastTenantId) VALUES (@ActorUserId, @TenantId);

        INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
        VALUES (@TenantId, @ActorUserId, 'User', 'Tenant.Created', 'Tenant', CAST(@TenantId AS VARCHAR (64)));

        -- Every new business starts on the default plan (PRICING §1), with no card.
        DECLARE @DefaultPlanId SMALLINT = (SELECT PlanId FROM dbo.KB_SubscriptionPlans WHERE IsDefaultForNewTenants = 1);
        IF @DefaultPlanId IS NOT NULL
        BEGIN
            INSERT dbo.KB_TenantSubscriptions (TenantId, PlanId, StatusCode) VALUES (@TenantId, @DefaultPlanId, 'Active');
            INSERT dbo.KB_SubscriptionEvents (TenantId, EventType, ToPlanId, ActorUserId) VALUES (@TenantId, 'Created', @DefaultPlanId, @ActorUserId);
        END

        -- Every business has an SMS wallet from the start, on every plan (spec §25–§26).
        INSERT dbo.KB_SmsWallets (TenantId) VALUES (@TenantId);

        -- SMS messages are off until the business switches them on; reminders then go 24 h and 2 h before, and
        -- low-balance alerts at 50, 20 and 0 credits (spec §27–§28).
        INSERT dbo.KB_SmsSettings (TenantId) VALUES (@TenantId);
        INSERT dbo.KB_SmsReminderRules (TenantId, LeadMinutes) VALUES (@TenantId, 1440), (@TenantId, 120);
        INSERT dbo.KB_SmsBalanceNotifications (TenantId, Threshold) VALUES (@TenantId, 50), (@TenantId, 20), (@TenantId, 0);

        COMMIT;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK;
        IF ERROR_NUMBER() IN (2601, 2627) AND ERROR_MESSAGE() LIKE N'%UQ_KB_Tenants_Slug%'
            THROW 50400, N'SlugUnavailable', 1;
        THROW;
    END CATCH
END
