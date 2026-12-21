CREATE OR ALTER PROCEDURE dbo.KB_SP_Tenant_Update
    @TenantId            INT,
    @ActorUserId         BIGINT,
    @ExpectedRowVersion  BINARY (8),
    @DisplayName         NVARCHAR (200),
    @TimeZoneId          VARCHAR (64),
    @DefaultCulture      VARCHAR (10),
    @CurrencyCode        CHAR (3)
AS
/*  Purpose : Update the current tenant's business details.
    Tenancy : Tenant-scoped. The actor must be an active member (50403 otherwise).
    Errors  : 50403, 50404, 50409.
    Result  : One row: RowVersion.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_TenantUsers
                    WHERE TenantId = @TenantId AND UserId = @ActorUserId AND StatusCode = 'Active')
        THROW 50403, N'Not a member of this business.', 1;

    BEGIN TRAN;

    UPDATE dbo.KB_Tenants
       SET DisplayName = @DisplayName, TimeZoneId = @TimeZoneId, DefaultCulture = @DefaultCulture,
           CurrencyCode = @CurrencyCode, ModifiedUtc = SYSUTCDATETIME(), ModifiedByUserId = @ActorUserId
     WHERE TenantId = @TenantId AND RowVersion = @ExpectedRowVersion;

    IF @@ROWCOUNT = 0
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM dbo.KB_Tenants WHERE TenantId = @TenantId)
            THROW 50404, N'Business not found.', 1;
        THROW 50409, N'Business details were changed by someone else.', 1;
    END

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, 'User', 'Tenant.Updated', 'Tenant', CAST(@TenantId AS VARCHAR (64)));

    COMMIT;

    SELECT RowVersion FROM dbo.KB_Tenants WHERE TenantId = @TenantId;
END
