CREATE OR ALTER PROCEDURE dbo.KB_SP_BusinessCategory_SetActive
    @Code         VARCHAR (50),
    @IsActive     BIT,
    @ActorUserId  BIGINT
AS
/*  Purpose : Offers a business category (and so its industries) to new businesses, or stops offering it.
              Businesses already using it are not affected. Audited.
    Tenancy : Platform (administrators only).
    Errors  : 50404 category not found.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRAN;
    UPDATE dbo.KB_BusinessCategories SET IsActive = @IsActive WHERE Code = @Code;
    IF @@ROWCOUNT = 0
        THROW 50404, N'Category not found.', 1;
    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (NULL, @ActorUserId, 'PlatformAdmin', CASE WHEN @IsActive = 1 THEN 'BusinessCategory.Activated' ELSE 'BusinessCategory.Deactivated' END,
            'BusinessCategory', @Code);
    COMMIT;
END
