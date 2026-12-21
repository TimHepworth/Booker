CREATE OR ALTER PROCEDURE dbo.KB_SP_ServicePackage_Save
    @TenantId            INT,
    @ActorUserId         BIGINT,
    @ServicePackageId    INT = NULL,
    @ExpectedRowVersion  BINARY (8) = NULL,
    @Name                NVARCHAR (200),
    @ServiceId           INT,
    @SessionCount        SMALLINT,
    @PriceAmount         DECIMAL (19, 4),
    @ValidityDays        SMALLINT = NULL,
    @IsActive            BIT,
    @SavedId             INT OUTPUT
AS
/*  Purpose : Add a session package (no id) or change one. Packages already sold keep what they were sold with.
              The currency is the business's.
    Tenancy : Tenant-scoped. Needs Services.Manage.
    Errors  : 50403; 50404; 50409.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Services.Manage'))
        THROW 50403, N'Not allowed.', 1;
    IF NOT EXISTS (SELECT 1 FROM dbo.KB_Services WHERE TenantId = @TenantId AND ServiceId = @ServiceId)
        THROW 50404, N'Service not found.', 1;

    DECLARE @Currency CHAR (3) = (SELECT CurrencyCode FROM dbo.KB_Tenants WHERE TenantId = @TenantId);

    IF @ServicePackageId IS NULL
    BEGIN
        INSERT dbo.KB_ServicePackages (TenantId, Name, ServiceId, SessionCount, PriceAmount, CurrencyCode, ValidityDays, IsActive)
        VALUES (@TenantId, @Name, @ServiceId, @SessionCount, @PriceAmount, @Currency, @ValidityDays, @IsActive);
        SET @SavedId = SCOPE_IDENTITY ();
    END
    ELSE
    BEGIN
        UPDATE dbo.KB_ServicePackages
           SET Name = @Name, ServiceId = @ServiceId, SessionCount = @SessionCount, PriceAmount = @PriceAmount, ValidityDays = @ValidityDays,
               IsActive = @IsActive
         WHERE TenantId = @TenantId AND ServicePackageId = @ServicePackageId
           AND (@ExpectedRowVersion IS NULL OR RowVersion = @ExpectedRowVersion);
        IF @@ROWCOUNT = 0
        BEGIN
            IF EXISTS (SELECT 1 FROM dbo.KB_ServicePackages WHERE TenantId = @TenantId AND ServicePackageId = @ServicePackageId)
                THROW 50409, N'Package was changed by someone else.', 1;
            THROW 50404, N'Package not found.', 1;
        END
        SET @SavedId = @ServicePackageId;
    END

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, 'User', 'ServicePackage.Save', 'ServicePackage', CAST(@SavedId AS VARCHAR (64)));
END
