CREATE OR ALTER PROCEDURE dbo.KB_SP_StaffAvailability_Replace
    @TenantId     INT,
    @ActorUserId  BIGINT,
    @StaffId      INT,
    @LocationId   INT = NULL,
    @Intervals    dbo.KB_TT_WeeklyInterval READONLY
AS
/*  Purpose : Replace a staff member's weekly working hours and breaks (Kind 'Working' or 'Break', local times)
              at one location (or for the business when @LocationId is null). Breaks must fall inside working hours.
    Tenancy : Tenant-scoped. The actor needs Staff.Manage (50403 otherwise).
    Errors  : 50400 HoursInvalid, HoursOverlap, BreakOutsideHours; 50403; 50404.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Staff.Manage'))
        THROW 50403, N'Not allowed.', 1;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_Staff WHERE TenantId = @TenantId AND StaffId = @StaffId)
        THROW 50404, N'Staff member not found.', 1;
    IF @LocationId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM dbo.KB_Locations WHERE TenantId = @TenantId AND LocationId = @LocationId)
        THROW 50404, N'Location not found.', 1;
    IF EXISTS (SELECT 1 FROM @Intervals WHERE Kind NOT IN ('Working', 'Break'))
        THROW 50400, N'HoursInvalid', 1;
    IF EXISTS (SELECT 1 FROM @Intervals WHERE DayOfWeek NOT BETWEEN 1 AND 7 OR EndLocal <= StartLocal)
        THROW 50400, N'HoursInvalid', 1;
    IF EXISTS (SELECT 1 FROM @Intervals AS a JOIN @Intervals AS b
                 ON a.DayOfWeek = b.DayOfWeek AND a.Kind = b.Kind AND a.StartLocal < b.EndLocal AND b.StartLocal < a.EndLocal
                AND (a.StartLocal <> b.StartLocal OR a.EndLocal <> b.EndLocal))
        THROW 50400, N'HoursOverlap', 1;
    IF EXISTS (SELECT 1 FROM @Intervals AS b
                WHERE b.Kind = 'Break'
                  AND NOT EXISTS (SELECT 1 FROM @Intervals AS w
                                   WHERE w.Kind = 'Working' AND w.DayOfWeek = b.DayOfWeek
                                     AND w.StartLocal <= b.StartLocal AND w.EndLocal >= b.EndLocal))
        THROW 50400, N'BreakOutsideHours', 1;

    BEGIN TRAN;

    DELETE dbo.KB_StaffAvailability
     WHERE TenantId = @TenantId AND StaffId = @StaffId
       AND (LocationId = @LocationId OR (LocationId IS NULL AND @LocationId IS NULL));

    INSERT dbo.KB_StaffAvailability (TenantId, StaffId, LocationId, DayOfWeek, StartLocal, EndLocal, Kind)
    SELECT @TenantId, @StaffId, @LocationId, DayOfWeek, StartLocal, EndLocal, Kind FROM @Intervals;

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, 'User', 'Staff.HoursChanged', 'Staff', CAST(@StaffId AS VARCHAR (64)));

    COMMIT;
END
