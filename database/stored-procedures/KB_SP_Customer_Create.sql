CREATE OR ALTER PROCEDURE dbo.KB_SP_Customer_Create
    @TenantId            INT,
    @ActorUserId         BIGINT,
    @DisplayName         NVARCHAR (200),
    @GivenName           NVARCHAR (100) = NULL,
    @FamilyName          NVARCHAR (100) = NULL,
    @Email               NVARCHAR (256) = NULL,
    @Phone               NVARCHAR (40) = NULL,
    @PreferredCulture    VARCHAR (10) = NULL,
    @SmsReminders        BIT = 1,
    @EmailReminders      BIT = 1,
    @AddressLine1     NVARCHAR (200) = NULL,
    @AddressLine2     NVARCHAR (200) = NULL,
    @City             NVARCHAR (100) = NULL,
    @Region           NVARCHAR (100) = NULL,
    @PostalCode       NVARCHAR (20)  = NULL,
    @CountryCode      CHAR (2)       = NULL,
    @CustomerId          BIGINT OUTPUT
AS
/*  Purpose : Add a customer.
    Tenancy : Tenant-scoped. Needs Customers.Manage (50403 otherwise).
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Customers.Manage'))
        THROW 50403, N'Not allowed.', 1;

    BEGIN TRAN;

    DECLARE @AddressId BIGINT = NULL;
    IF @AddressLine1 IS NULL
        SET @AddressId = NULL;
    ELSE IF @AddressId IS NULL
    BEGIN
        INSERT dbo.KB_Addresses (TenantId, Line1, Line2, City, Region, PostalCode, CountryCode)
        VALUES (@TenantId, @AddressLine1, @AddressLine2, ISNULL(@City, N''), @Region, @PostalCode, ISNULL(@CountryCode, 'GB'));
        SET @AddressId = SCOPE_IDENTITY();
    END
    ELSE
        UPDATE dbo.KB_Addresses
           SET Line1 = @AddressLine1, Line2 = @AddressLine2, City = ISNULL(@City, N''), Region = @Region,
               PostalCode = @PostalCode, CountryCode = ISNULL(@CountryCode, 'GB')
         WHERE TenantId = @TenantId AND AddressId = @AddressId;

    INSERT dbo.KB_Customers
        (TenantId, DisplayName, GivenName, FamilyName, Email, Phone, PreferredCulture, AddressId, SmsReminders, EmailReminders,
         PreferencesUpdatedUtc, CreatedByUserId)
    VALUES (@TenantId, @DisplayName, @GivenName, @FamilyName, @Email, @Phone, @PreferredCulture, @AddressId, @SmsReminders, @EmailReminders,
            SYSUTCDATETIME(), @ActorUserId);
    SET @CustomerId = SCOPE_IDENTITY();

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, 'User', 'Customer.Created', 'Customer', CAST(@CustomerId AS VARCHAR (64)));

    COMMIT;
END
