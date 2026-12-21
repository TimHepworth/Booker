CREATE OR ALTER PROCEDURE dbo.KB_SP_ServiceCategory_Save
    @TenantId           INT,
    @ActorUserId        BIGINT,
    @ServiceCategoryId  INT = NULL,
    @Name               NVARCHAR (100),
    @SortOrder          SMALLINT,
    @SavedId            INT OUTPUT
AS
/*  Purpose : Add a service category (no id) or rename and reorder one.
    Tenancy : Tenant-scoped. Needs Services.Manage.
    Errors  : 50403; 50404; 2627 on a duplicate name.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Services.Manage'))
        THROW 50403, N'Not allowed.', 1;

    IF @ServiceCategoryId IS NULL
    BEGIN
        INSERT dbo.KB_ServiceCategories (TenantId, Name, SortOrder) VALUES (@TenantId, @Name, @SortOrder);
        SET @SavedId = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        UPDATE dbo.KB_ServiceCategories SET Name = @Name, SortOrder = @SortOrder
         WHERE TenantId = @TenantId AND ServiceCategoryId = @ServiceCategoryId;
        IF @@ROWCOUNT = 0
            THROW 50404, N'Category not found.', 1;
        SET @SavedId = @ServiceCategoryId;
    END
END
