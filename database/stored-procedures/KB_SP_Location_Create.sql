CREATE OR ALTER PROCEDURE dbo.KB_SP_Location_Create
    @TenantId         INT,
    @ActorUserId      BIGINT,
    @Name             NVARCHAR (200),
    @TimeZoneId       VARCHAR (64),
    @Phone            NVARCHAR (40) = NULL,
    @SortOrder        SMALLINT = 0,
    @AddressLine1     NVARCHAR (200) = NULL,
    @AddressLine2     NVARCHAR (200) = NULL,
    @City             NVARCHAR (100) = NULL,
    @Region           NVARCHAR (100) = NULL,
    @PostalCode       NVARCHAR (20)  = NULL,
    @CountryCode      CHAR (2)       = NULL,
    @LocationId       INT OUTPUT
AS
/*  Purpose : Add a business location.
    Tenancy : Tenant-scoped. The actor needs Business.Manage (50403 otherwise).
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Business.Manage'))
        THROW 50403, N'Not allowed.', 1;

    BEGIN TRAN;

    -- Active locations count against the plan's location limit (52001 MaximumLocations).
    EXEC dbo.KB_SP_SubscriptionLimit_Ensure @TenantId = @TenantId, @FeatureKey = 'MaximumLocations';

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

    INSERT dbo.KB_Locations (TenantId, Name, AddressId, TimeZoneId, Phone, SortOrder, CreatedByUserId)
    VALUES (@TenantId, @Name, @AddressId, @TimeZoneId, @Phone, @SortOrder, @ActorUserId);
    SET @LocationId = SCOPE_IDENTITY();

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, 'User', 'Location.Created', 'Location', CAST(@LocationId AS VARCHAR (64)));

    COMMIT;
END
