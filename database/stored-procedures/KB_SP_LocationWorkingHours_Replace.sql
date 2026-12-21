CREATE OR ALTER PROCEDURE dbo.KB_SP_LocationWorkingHours_Replace
    @TenantId     INT,
    @ActorUserId  BIGINT,
    @LocationId   INT,
    @Intervals    dbo.KB_TT_WeeklyInterval READONLY
AS
/*  Purpose : Replace a location's weekly opening hours (local times). Several intervals a day = split hours.
    Tenancy : Tenant-scoped. The actor needs Business.Manage (50403 otherwise).
    Errors  : 50400 HoursInvalid, HoursOverlap; 50403; 50404.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Business.Manage'))
        THROW 50403, N'Not allowed.', 1;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_Locations WHERE TenantId = @TenantId AND LocationId = @LocationId)
        THROW 50404, N'Location not found.', 1;

    IF EXISTS (SELECT 1 FROM @Intervals WHERE DayOfWeek NOT BETWEEN 1 AND 7 OR EndLocal <= StartLocal)
        THROW 50400, N'HoursInvalid', 1;
    IF EXISTS (SELECT 1 FROM @Intervals AS a JOIN @Intervals AS b
                 ON a.DayOfWeek = b.DayOfWeek AND a.Kind = b.Kind AND a.StartLocal < b.EndLocal AND b.StartLocal < a.EndLocal
                AND (a.StartLocal <> b.StartLocal OR a.EndLocal <> b.EndLocal))
        THROW 50400, N'HoursOverlap', 1;

    BEGIN TRAN;

    DELETE dbo.KB_LocationWorkingHours WHERE TenantId = @TenantId AND LocationId = @LocationId;

    INSERT dbo.KB_LocationWorkingHours (TenantId, LocationId, DayOfWeek, OpensLocal, ClosesLocal)
    SELECT @TenantId, @LocationId, DayOfWeek, StartLocal, EndLocal FROM @Intervals;

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, 'User', 'Location.HoursChanged', 'Location', CAST(@LocationId AS VARCHAR (64)));

    COMMIT;
END
