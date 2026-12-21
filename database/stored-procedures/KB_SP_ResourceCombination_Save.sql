CREATE OR ALTER PROCEDURE dbo.KB_SP_ResourceCombination_Save
    @TenantId               INT,
    @ActorUserId            BIGINT,
    @ResourceCombinationId  INT = NULL,
    @ExpectedRowVersion     BINARY (8) = NULL,
    @Name                   NVARCHAR (200),
    @IsActive               BIT,
    @SortOrder              SMALLINT,
    @ResourceIds            dbo.KB_TT_IdList READONLY,
    @SavedId                INT OUTPUT
AS
/*  Purpose : Add a resource combination (no id) or change one, replacing its members. Members are two or more
              resources of one type that is not pooled; the combination takes that type.
    Tenancy : Tenant-scoped. Every resource must belong to @TenantId. Needs Resources.Manage.
    Errors  : 50400 Combinations.MembersInvalid; 50403; 50404; 50409.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Resources.Manage'))
        THROW 50403, N'Not allowed.', 1;
    IF EXISTS (SELECT 1 FROM @ResourceIds AS i WHERE NOT EXISTS (SELECT 1 FROM dbo.KB_Resources AS r WHERE r.TenantId = @TenantId AND r.ResourceId = i.Id))
        THROW 50404, N'Resource not found.', 1;

    DECLARE @Types INT, @TypeId INT, @Members INT, @Pooled BIT;
    SELECT @Types = COUNT(DISTINCT r.ResourceTypeId), @TypeId = MIN(r.ResourceTypeId), @Members = COUNT(*), @Pooled = MAX(CAST(t.IsPooled AS TINYINT))
      FROM dbo.KB_Resources AS r
      JOIN dbo.KB_ResourceTypes AS t ON t.TenantId = r.TenantId AND t.ResourceTypeId = r.ResourceTypeId
     WHERE r.TenantId = @TenantId AND r.ResourceId IN (SELECT Id FROM @ResourceIds);
    IF @Members < 2 OR @Types <> 1 OR @Pooled = 1
        THROW 50400, N'Combinations.MembersInvalid', 1;

    BEGIN TRAN;

    IF @ResourceCombinationId IS NULL
    BEGIN
        INSERT dbo.KB_ResourceCombinations (TenantId, ResourceTypeId, Name, IsActive, SortOrder) VALUES (@TenantId, @TypeId, @Name, @IsActive, @SortOrder);
        SET @SavedId = SCOPE_IDENTITY ();
    END
    ELSE
    BEGIN
        UPDATE dbo.KB_ResourceCombinations SET ResourceTypeId = @TypeId, Name = @Name, IsActive = @IsActive, SortOrder = @SortOrder
         WHERE TenantId = @TenantId AND ResourceCombinationId = @ResourceCombinationId
           AND (@ExpectedRowVersion IS NULL OR RowVersion = @ExpectedRowVersion);
        IF @@ROWCOUNT = 0
        BEGIN
            IF EXISTS (SELECT 1 FROM dbo.KB_ResourceCombinations WHERE TenantId = @TenantId AND ResourceCombinationId = @ResourceCombinationId)
                THROW 50409, N'Combination was changed by someone else.', 1;
            THROW 50404, N'Combination not found.', 1;
        END
        SET @SavedId = @ResourceCombinationId;
    END

    DELETE dbo.KB_ResourceCombinationMembers WHERE TenantId = @TenantId AND ResourceCombinationId = @SavedId;
    INSERT dbo.KB_ResourceCombinationMembers (TenantId, ResourceCombinationId, ResourceId) SELECT DISTINCT @TenantId, @SavedId, CAST(Id AS INT) FROM @ResourceIds;

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, 'User', 'ResourceCombination.Save', 'ResourceCombination', CAST(@SavedId AS VARCHAR (64)));

    COMMIT;
END
