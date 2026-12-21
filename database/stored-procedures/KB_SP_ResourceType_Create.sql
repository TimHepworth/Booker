CREATE OR ALTER PROCEDURE dbo.KB_SP_ResourceType_Create
    @TenantId         INT,
    @ActorUserId      BIGINT,
    @TypeKey          VARCHAR (50),
    @Name             NVARCHAR (100),
    @IsPooled         BIT,
    @DefaultCapacity  SMALLINT,
    @ResourceTypeId   INT OUTPUT
AS
/*  Purpose : Add the business's own resource type (template types are added when the industry is applied).
    Tenancy : Tenant-scoped. Needs Resources.Manage (50403 otherwise).
    Errors  : 50403; 2627 on a duplicate key.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Resources.Manage'))
        THROW 50403, N'Not allowed.', 1;

    INSERT dbo.KB_ResourceTypes (TenantId, TypeKey, Name, IsPooled, DefaultCapacity, SortOrder)
    VALUES (@TenantId, @TypeKey, @Name, @IsPooled, @DefaultCapacity,
            ISNULL((SELECT MAX(SortOrder) + 10 FROM dbo.KB_ResourceTypes WHERE TenantId = @TenantId), 10));
    SET @ResourceTypeId = SCOPE_IDENTITY();
END
