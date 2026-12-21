CREATE OR ALTER PROCEDURE dbo.KB_SP_ServiceArea_Save
    @TenantId            INT,
    @ActorUserId         BIGINT,
    @ServiceAreaId       INT = NULL,
    @ExpectedRowVersion  BINARY (8) = NULL,
    @Name                NVARCHAR (100),
    @TravelMinutes       SMALLINT = NULL,
    @IsActive            BIT,
    @Prefixes            dbo.KB_TT_Text READONLY,
    @StaffIds            dbo.KB_TT_IdList READONLY,
    @SavedId             INT OUTPUT
AS
/*  Purpose : Add a service area (no id) or change one, replacing its postal-code prefixes (stored upper case
              without spaces) and the staff who cover it, in one step.
    Tenancy : Tenant-scoped. Every staff id must belong to @TenantId. Needs Staff.Manage.
    Errors  : 50400 ServiceAreas.PrefixInvalid; 50403; 50404; 50409.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Staff.Manage'))
        THROW 50403, N'Not allowed.', 1;
    IF EXISTS (SELECT 1 FROM @StaffIds AS i WHERE NOT EXISTS (SELECT 1 FROM dbo.KB_Staff AS s WHERE s.TenantId = @TenantId AND s.StaffId = i.Id))
        THROW 50404, N'Staff member not found.', 1;

    DECLARE @Clean TABLE (Prefix VARCHAR (10) PRIMARY KEY);
    INSERT @Clean (Prefix)
    SELECT DISTINCT LEFT(UPPER(REPLACE(Value, N' ', N'')), 10) FROM @Prefixes WHERE LEN(REPLACE(Value, N' ', N'')) > 0;
    IF EXISTS (SELECT 1 FROM @Clean WHERE Prefix LIKE '%[^A-Z0-9]%')
       OR EXISTS (SELECT 1 FROM @Prefixes WHERE LEN(REPLACE(Value, N' ', N'')) > 10)
        THROW 50400, N'ServiceAreas.PrefixInvalid', 1;

    BEGIN TRAN;

    IF @ServiceAreaId IS NULL
    BEGIN
        INSERT dbo.KB_ServiceAreas (TenantId, Name, TravelMinutes, IsActive) VALUES (@TenantId, @Name, @TravelMinutes, @IsActive);
        SET @SavedId = SCOPE_IDENTITY ();
    END
    ELSE
    BEGIN
        UPDATE dbo.KB_ServiceAreas SET Name = @Name, TravelMinutes = @TravelMinutes, IsActive = @IsActive
         WHERE TenantId = @TenantId AND ServiceAreaId = @ServiceAreaId AND (@ExpectedRowVersion IS NULL OR RowVersion = @ExpectedRowVersion);
        IF @@ROWCOUNT = 0
        BEGIN
            IF EXISTS (SELECT 1 FROM dbo.KB_ServiceAreas WHERE TenantId = @TenantId AND ServiceAreaId = @ServiceAreaId)
                THROW 50409, N'Area was changed by someone else.', 1;
            THROW 50404, N'Area not found.', 1;
        END
        SET @SavedId = @ServiceAreaId;
    END

    DELETE dbo.KB_ServiceAreaPostcodes WHERE TenantId = @TenantId AND ServiceAreaId = @SavedId;
    INSERT dbo.KB_ServiceAreaPostcodes (TenantId, ServiceAreaId, Prefix) SELECT @TenantId, @SavedId, Prefix FROM @Clean;

    DELETE dbo.KB_StaffServiceAreas WHERE TenantId = @TenantId AND ServiceAreaId = @SavedId;
    INSERT dbo.KB_StaffServiceAreas (TenantId, StaffId, ServiceAreaId) SELECT DISTINCT @TenantId, CAST(Id AS INT), @SavedId FROM @StaffIds;

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, 'User', 'ServiceArea.Save', 'ServiceArea', CAST(@SavedId AS VARCHAR (64)));

    COMMIT;
END
