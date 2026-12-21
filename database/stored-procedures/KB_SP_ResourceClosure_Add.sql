CREATE OR ALTER PROCEDURE dbo.KB_SP_ResourceClosure_Add
    @TenantId           INT,
    @ActorUserId        BIGINT,
    @ResourceId         INT,
    @StartUtc           DATETIME2 (0),
    @EndUtc             DATETIME2 (0),
    @Reason             NVARCHAR (200) = NULL,
    @ResourceClosureId  BIGINT OUTPUT
AS
/*  Purpose : Take a resource out of use for a period (maintenance, repairs).
    Tenancy : Tenant-scoped. Needs Resources.Manage.
    Errors  : 50400 DateRangeInvalid; 50403; 50404.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Resources.Manage'))
        THROW 50403, N'Not allowed.', 1;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_Resources WHERE TenantId = @TenantId AND ResourceId = @ResourceId)
        THROW 50404, N'Resource not found.', 1;
    IF @EndUtc <= @StartUtc
        THROW 50400, N'DateRangeInvalid', 1;

    INSERT dbo.KB_ResourceClosures (TenantId, ResourceId, StartUtc, EndUtc, Reason, CreatedByUserId)
    VALUES (@TenantId, @ResourceId, @StartUtc, @EndUtc, @Reason, @ActorUserId);
    SET @ResourceClosureId = SCOPE_IDENTITY();
END
