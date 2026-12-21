CREATE OR ALTER PROCEDURE dbo.KB_SP_CustomFieldDefinition_Update
    @TenantId                 INT,
    @ActorUserId              BIGINT,
    @CustomFieldDefinitionId  INT,
    @ExpectedRowVersion       BINARY (8),
    @IsRequired               BIT,
    @MaxLength                SMALLINT = NULL,
    @MinValue                 DECIMAL (19, 4) = NULL,
    @MaxValue                 DECIMAL (19, 4) = NULL,
    @ShowInDiary              BIT,
    @ShowInPublicBooking      BIT,
    @SortOrder                SMALLINT,
    @IsActive                 BIT,
    @Labels                   dbo.KB_TT_CultureText READONLY
AS
/*  Purpose : Change a custom field's rules, labels and visibility, or switch it off. The key, entity and data
              type never change (create a new field instead), so stored values stay valid (TEMPLATE_SCHEMA §6).
              Empty @Labels keeps the existing labels.
    Tenancy : Tenant-scoped. The actor needs Business.Manage (50403 otherwise).
    Errors  : 50403, 50404, 50409.
    Result  : One row: RowVersion.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Business.Manage'))
        THROW 50403, N'Not allowed to manage this business.', 1;

    BEGIN TRAN;

    UPDATE dbo.KB_CustomFieldDefinitions
       SET IsRequired = @IsRequired, MaxLength = @MaxLength, MinValue = @MinValue, MaxValue = @MaxValue,
           ShowInDiary = @ShowInDiary, ShowInPublicBooking = @ShowInPublicBooking, SortOrder = @SortOrder, IsActive = @IsActive
     WHERE TenantId = @TenantId AND CustomFieldDefinitionId = @CustomFieldDefinitionId AND RowVersion = @ExpectedRowVersion;

    IF @@ROWCOUNT = 0
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM dbo.KB_CustomFieldDefinitions WHERE TenantId = @TenantId AND CustomFieldDefinitionId = @CustomFieldDefinitionId)
            THROW 50404, N'Custom field not found.', 1;
        THROW 50409, N'Custom field was changed by someone else.', 1;
    END

    IF EXISTS (SELECT 1 FROM @Labels WHERE TextKey = 'Label')
    BEGIN
        DELETE dbo.KB_CustomFieldLabels WHERE TenantId = @TenantId AND CustomFieldDefinitionId = @CustomFieldDefinitionId;
        INSERT dbo.KB_CustomFieldLabels (TenantId, CustomFieldDefinitionId, Culture, Label)
        SELECT @TenantId, @CustomFieldDefinitionId, Culture, LEFT(TextValue, 200) FROM @Labels WHERE TextKey = 'Label';
    END

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, 'User', 'CustomField.Updated', 'CustomFieldDefinition', CAST(@CustomFieldDefinitionId AS VARCHAR (64)));

    COMMIT;

    SELECT RowVersion FROM dbo.KB_CustomFieldDefinitions WHERE TenantId = @TenantId AND CustomFieldDefinitionId = @CustomFieldDefinitionId;
END
