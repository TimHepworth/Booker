CREATE OR ALTER PROCEDURE dbo.KB_SP_LocationClosure_Add
    @TenantId           INT,
    @ActorUserId        BIGINT,
    @LocationId         INT,
    @StartDate          DATE,
    @EndDate            DATE,
    @Reason             NVARCHAR (200) = NULL,
    @LocationClosureId  BIGINT OUTPUT
AS
/*  Purpose : Close a location for whole days (local dates).
    Tenancy : Tenant-scoped. The actor needs Business.Manage (50403 otherwise).
    Errors  : 50400 DateRangeInvalid; 50403; 50404.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Business.Manage'))
        THROW 50403, N'Not allowed.', 1;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_Locations WHERE TenantId = @TenantId AND LocationId = @LocationId)
        THROW 50404, N'Location not found.', 1;
    IF @EndDate < @StartDate
        THROW 50400, N'DateRangeInvalid', 1;

    INSERT dbo.KB_LocationClosures (TenantId, LocationId, StartDate, EndDate, Reason, CreatedByUserId)
    VALUES (@TenantId, @LocationId, @StartDate, @EndDate, @Reason, @ActorUserId);
    SET @LocationClosureId = SCOPE_IDENTITY();
END
