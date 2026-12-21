CREATE OR ALTER PROCEDURE dbo.KB_SP_Location_Update
    @TenantId            INT,
    @ActorUserId         BIGINT,
    @LocationId          INT,
    @ExpectedRowVersion  BINARY (8),
    @Name                NVARCHAR (200),
    @TimeZoneId          VARCHAR (64),
    @Phone               NVARCHAR (40) = NULL,
    @SortOrder           SMALLINT,
    @IsActive            BIT,
    @AddressLine1     NVARCHAR (200) = NULL,
    @AddressLine2     NVARCHAR (200) = NULL,
    @City             NVARCHAR (100) = NULL,
    @Region           NVARCHAR (100) = NULL,
    @PostalCode       NVARCHAR (20)  = NULL,
    @CountryCode      CHAR (2)       = NULL
AS
/*  Purpose : Change a location's details, or switch it off (it is never deleted: appointments refer to it).
    Tenancy : Tenant-scoped. The actor needs Business.Manage (50403 otherwise).
    Errors  : 50403, 50404, 50409; 52001 MaximumLocations.
    Result  : One row: RowVersion.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Business.Manage'))
        THROW 50403, N'Not allowed.', 1;

    BEGIN TRAN;

    -- Switching a location on again counts against the plan's location limit.
    IF @IsActive = 1 AND EXISTS (SELECT 1 FROM dbo.KB_Locations WHERE TenantId = @TenantId AND LocationId = @LocationId AND IsActive = 0)
        EXEC dbo.KB_SP_SubscriptionLimit_Ensure @TenantId = @TenantId, @FeatureKey = 'MaximumLocations';

    DECLARE @OldAddressId BIGINT = (SELECT AddressId FROM dbo.KB_Locations WITH (UPDLOCK)
                                     WHERE TenantId = @TenantId AND LocationId = @LocationId);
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

    UPDATE dbo.KB_Locations
       SET Name = @Name, TimeZoneId = @TimeZoneId, Phone = @Phone, SortOrder = @SortOrder, IsActive = @IsActive,
           AddressId = @AddressId, ModifiedUtc = SYSUTCDATETIME(), ModifiedByUserId = @ActorUserId
     WHERE TenantId = @TenantId AND LocationId = @LocationId AND RowVersion = @ExpectedRowVersion;

    IF @@ROWCOUNT = 0
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM dbo.KB_Locations WHERE TenantId = @TenantId AND LocationId = @LocationId)
            THROW 50404, N'Location not found.', 1;
        THROW 50409, N'Location was changed by someone else.', 1;
    END

    IF @OldAddressId IS NOT NULL AND @AddressId IS NULL
        DELETE dbo.KB_Addresses WHERE TenantId = @TenantId AND AddressId = @OldAddressId;

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, 'User', 'Location.Updated', 'Location', CAST(@LocationId AS VARCHAR (64)));

    COMMIT;

    SELECT RowVersion FROM dbo.KB_Locations WHERE TenantId = @TenantId AND LocationId = @LocationId;
END
