CREATE OR ALTER PROCEDURE dbo.KB_SP_Customer_Update
    @TenantId            INT,
    @ActorUserId         BIGINT,
    @CustomerId          BIGINT,
    @ExpectedRowVersion  BINARY (8),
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
    @CountryCode      CHAR (2)       = NULL
AS
/*  Purpose : Change a customer's details and communication preferences.
    Tenancy : Tenant-scoped. Needs Customers.Manage.
    Errors  : 50403, 50404, 50409.
    Result  : One row: RowVersion.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Customers.Manage'))
        THROW 50403, N'Not allowed.', 1;

    BEGIN TRAN;

    DECLARE @OldAddressId BIGINT, @OldSms BIT, @OldEmail BIT;
    SELECT @OldAddressId = AddressId, @OldSms = SmsReminders, @OldEmail = EmailReminders
      FROM dbo.KB_Customers WITH (UPDLOCK) WHERE TenantId = @TenantId AND CustomerId = @CustomerId;
    DECLARE @AddressId BIGINT = @OldAddressId;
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

    UPDATE dbo.KB_Customers
       SET DisplayName = @DisplayName, GivenName = @GivenName, FamilyName = @FamilyName, Email = @Email, Phone = @Phone,
           PreferredCulture = @PreferredCulture, AddressId = @AddressId, SmsReminders = @SmsReminders, EmailReminders = @EmailReminders,
           PreferencesUpdatedUtc = CASE WHEN @SmsReminders <> @OldSms OR @EmailReminders <> @OldEmail THEN SYSUTCDATETIME() ELSE PreferencesUpdatedUtc END,
           ModifiedUtc = SYSUTCDATETIME(), ModifiedByUserId = @ActorUserId
     WHERE TenantId = @TenantId AND CustomerId = @CustomerId AND RowVersion = @ExpectedRowVersion;

    IF @@ROWCOUNT = 0
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM dbo.KB_Customers WHERE TenantId = @TenantId AND CustomerId = @CustomerId)
            THROW 50404, N'Customer not found.', 1;
        THROW 50409, N'Customer was changed by someone else.', 1;
    END

    IF @OldAddressId IS NOT NULL AND @AddressId IS NULL
        DELETE dbo.KB_Addresses WHERE TenantId = @TenantId AND AddressId = @OldAddressId;

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, 'User', 'Customer.Updated', 'Customer', CAST(@CustomerId AS VARCHAR (64)));

    COMMIT;

    SELECT RowVersion FROM dbo.KB_Customers WHERE TenantId = @TenantId AND CustomerId = @CustomerId;
END
