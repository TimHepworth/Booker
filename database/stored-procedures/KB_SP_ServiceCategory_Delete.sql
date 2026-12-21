CREATE OR ALTER PROCEDURE dbo.KB_SP_ServiceCategory_Delete
    @TenantId           INT,
    @ActorUserId        BIGINT,
    @ServiceCategoryId  INT
AS
/*  Purpose : Delete a service category. Its services stay, without a category.
    Tenancy : Tenant-scoped. Needs Services.Manage.
    Errors  : 50403, 50404.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Services.Manage'))
        THROW 50403, N'Not allowed.', 1;

    BEGIN TRAN;
    UPDATE dbo.KB_Services SET ServiceCategoryId = NULL
     WHERE TenantId = @TenantId AND ServiceCategoryId = @ServiceCategoryId;
    DELETE dbo.KB_ServiceCategories WHERE TenantId = @TenantId AND ServiceCategoryId = @ServiceCategoryId;
    IF @@ROWCOUNT = 0
        THROW 50404, N'Category not found.', 1;
    COMMIT;
END
