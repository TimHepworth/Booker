CREATE OR ALTER PROCEDURE dbo.KB_SP_StaffTimeOff_Add
    @TenantId        INT,
    @ActorUserId     BIGINT,
    @StaffId         INT,
    @StartUtc        DATETIME2 (0),
    @EndUtc          DATETIME2 (0),
    @Kind            VARCHAR (10),
    @Note            NVARCHAR (200) = NULL,
    @StaffTimeOffId  BIGINT OUTPUT
AS
/*  Purpose : Record a holiday, time off or sickness for a staff member.
    Tenancy : Tenant-scoped. The actor needs Staff.Manage (50403 otherwise).
    Errors  : 50400 DateRangeInvalid; 50403; 50404.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Staff.Manage'))
        THROW 50403, N'Not allowed.', 1;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_Staff WHERE TenantId = @TenantId AND StaffId = @StaffId)
        THROW 50404, N'Staff member not found.', 1;
    IF @EndUtc <= @StartUtc
        THROW 50400, N'DateRangeInvalid', 1;

    INSERT dbo.KB_StaffTimeOff (TenantId, StaffId, StartUtc, EndUtc, Kind, Note, CreatedByUserId)
    VALUES (@TenantId, @StaffId, @StartUtc, @EndUtc, @Kind, @Note, @ActorUserId);
    SET @StaffTimeOffId = SCOPE_IDENTITY();
END
