CREATE OR ALTER PROCEDURE dbo.KB_SP_SchedulePeriod_Save
    @TenantId            INT,
    @ActorUserId         BIGINT,
    @SchedulePeriodId    INT = NULL,
    @ExpectedRowVersion  BINARY (8) = NULL,
    @Name                NVARCHAR (100),
    @Kind                VARCHAR (10),
    @StartLocalDate      DATE,
    @EndLocalDate        DATE,
    @IsActive            BIT,
    @SavedId             INT OUTPUT
AS
/*  Purpose : Add a schedule period (no id) or change one. Series already tied to it keep the dates they were made
              with.
    Tenancy : Tenant-scoped. Needs Business.Manage.
    Errors  : 50400 SchedulePeriods.DatesInvalid; 50403; 50404; 50409.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Business.Manage'))
        THROW 50403, N'Not allowed.', 1;
    IF @EndLocalDate < @StartLocalDate OR DATEDIFF (DAY, @StartLocalDate, @EndLocalDate) > 731
        THROW 50400, N'SchedulePeriods.DatesInvalid', 1;

    IF @SchedulePeriodId IS NULL
    BEGIN
        INSERT dbo.KB_SchedulePeriods (TenantId, Name, Kind, StartLocalDate, EndLocalDate, IsActive)
        VALUES (@TenantId, @Name, @Kind, @StartLocalDate, @EndLocalDate, @IsActive);
        SET @SavedId = SCOPE_IDENTITY ();
    END
    ELSE
    BEGIN
        UPDATE dbo.KB_SchedulePeriods
           SET Name = @Name, Kind = @Kind, StartLocalDate = @StartLocalDate, EndLocalDate = @EndLocalDate, IsActive = @IsActive
         WHERE TenantId = @TenantId AND SchedulePeriodId = @SchedulePeriodId AND (@ExpectedRowVersion IS NULL OR RowVersion = @ExpectedRowVersion);
        IF @@ROWCOUNT = 0
        BEGIN
            IF EXISTS (SELECT 1 FROM dbo.KB_SchedulePeriods WHERE TenantId = @TenantId AND SchedulePeriodId = @SchedulePeriodId)
                THROW 50409, N'Period was changed by someone else.', 1;
            THROW 50404, N'Period not found.', 1;
        END
        SET @SavedId = @SchedulePeriodId;
    END

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, 'User', 'SchedulePeriod.Save', 'SchedulePeriod', CAST(@SavedId AS VARCHAR (64)));
END
