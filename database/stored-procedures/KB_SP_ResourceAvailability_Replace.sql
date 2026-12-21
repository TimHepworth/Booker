CREATE OR ALTER PROCEDURE dbo.KB_SP_ResourceAvailability_Replace
    @TenantId     INT,
    @ActorUserId  BIGINT,
    @ResourceId   INT,
    @Intervals    dbo.KB_TT_WeeklyInterval READONLY
AS
/*  Purpose : Replace a resource's weekly availability. No rows = the resource follows its location's hours.
    Tenancy : Tenant-scoped. Needs Resources.Manage.
    Errors  : 50400 HoursInvalid, HoursOverlap; 50403; 50404.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Resources.Manage'))
        THROW 50403, N'Not allowed.', 1;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_Resources WHERE TenantId = @TenantId AND ResourceId = @ResourceId)
        THROW 50404, N'Resource not found.', 1;

    IF EXISTS (SELECT 1 FROM @Intervals WHERE DayOfWeek NOT BETWEEN 1 AND 7 OR EndLocal <= StartLocal)
        THROW 50400, N'HoursInvalid', 1;
    IF EXISTS (SELECT 1 FROM @Intervals AS a JOIN @Intervals AS b
                 ON a.DayOfWeek = b.DayOfWeek AND a.Kind = b.Kind AND a.StartLocal < b.EndLocal AND b.StartLocal < a.EndLocal
                AND (a.StartLocal <> b.StartLocal OR a.EndLocal <> b.EndLocal))
        THROW 50400, N'HoursOverlap', 1;

    BEGIN TRAN;
    DELETE dbo.KB_ResourceAvailability WHERE TenantId = @TenantId AND ResourceId = @ResourceId;
    INSERT dbo.KB_ResourceAvailability (TenantId, ResourceId, DayOfWeek, StartLocal, EndLocal)
    SELECT @TenantId, @ResourceId, DayOfWeek, StartLocal, EndLocal FROM @Intervals;
    COMMIT;
END
