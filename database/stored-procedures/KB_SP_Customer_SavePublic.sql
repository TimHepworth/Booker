CREATE OR ALTER PROCEDURE dbo.KB_SP_Customer_SavePublic
    @TenantId            INT,
    @DisplayName         NVARCHAR (200),
    @Email               NVARCHAR (256),
    @Phone               NVARCHAR (40) = NULL,
    @PreferredCulture    VARCHAR (10) = NULL,
    @AddressLine1        NVARCHAR (200) = NULL,
    @AddressLine2        NVARCHAR (200) = NULL,
    @City                NVARCHAR (100) = NULL,
    @PostalCode          NVARCHAR (20) = NULL,
    @CountryCode         CHAR (2) = NULL,
    @RecipientTypeKey    VARCHAR (50) = NULL,
    @RecipientName       NVARCHAR (200) = NULL,
    @CustomerId          BIGINT OUTPUT,
    @AddressId           BIGINT OUTPUT,
    @ServiceRecipientId  BIGINT OUTPUT
AS
/*  Purpose : A customer booking online. Finds the business's customer with this email (not archived) or adds one;
              never changes what the business already holds about an existing customer, and never returns it.
              Optionally stores the address the appointment is at and the recipient the booking is for (an existing
              recipient of the customer with the same type and name is reused).
    Tenancy : Tenant-scoped; @TenantId comes from the slug the page was opened with. No member is involved.
    Result  : Output ids only.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    BEGIN TRAN;

    SELECT TOP (1) @CustomerId = c.CustomerId
      FROM dbo.KB_Customers AS c WITH (UPDLOCK, HOLDLOCK)
     WHERE c.TenantId = @TenantId AND c.Email = @Email AND c.IsArchived = 0
     ORDER BY c.CustomerId;

    SET @AddressId = NULL;
    IF @AddressLine1 IS NOT NULL
    BEGIN
        INSERT dbo.KB_Addresses (TenantId, Line1, Line2, City, Region, PostalCode, CountryCode)
        VALUES (@TenantId, @AddressLine1, @AddressLine2, ISNULL(@City, N''), NULL, @PostalCode, ISNULL(@CountryCode, 'GB'));
        SET @AddressId = SCOPE_IDENTITY();
    END

    IF @CustomerId IS NULL
    BEGIN
        INSERT dbo.KB_Customers
            (TenantId, DisplayName, Email, Phone, PreferredCulture, AddressId, SmsReminders, EmailReminders, PreferencesUpdatedUtc, CreatedByUserId)
        VALUES (@TenantId, @DisplayName, @Email, @Phone, @PreferredCulture, @AddressId, 1, 1, SYSUTCDATETIME(), NULL);
        SET @CustomerId = SCOPE_IDENTITY();

        INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
        VALUES (@TenantId, NULL, 'Public', 'Customer.Created', 'Customer', CAST(@CustomerId AS VARCHAR (64)));
    END

    SET @ServiceRecipientId = NULL;
    IF @RecipientTypeKey IS NOT NULL AND @RecipientName IS NOT NULL
    BEGIN
        SELECT TOP (1) @ServiceRecipientId = r.ServiceRecipientId
          FROM dbo.KB_ServiceRecipients AS r
         WHERE r.TenantId = @TenantId AND r.CustomerId = @CustomerId AND r.RecipientTypeKey = @RecipientTypeKey
           AND r.DisplayName = @RecipientName AND r.IsArchived = 0
         ORDER BY r.ServiceRecipientId;

        IF @ServiceRecipientId IS NULL
        BEGIN
            INSERT dbo.KB_ServiceRecipients (TenantId, CustomerId, RecipientTypeKey, DisplayName, CreatedByUserId)
            VALUES (@TenantId, @CustomerId, @RecipientTypeKey, @RecipientName, NULL);
            SET @ServiceRecipientId = SCOPE_IDENTITY();
        END
    END

    COMMIT;
END
