CREATE OR ALTER PROCEDURE dbo.KB_SP_CustomFieldDefinition_Create
    @TenantId             INT,
    @ActorUserId          BIGINT,
    @EntityType           VARCHAR (20),
    @FieldKey             VARCHAR (50),
    @DataType             VARCHAR (20),
    @IsRequired           BIT,
    @MaxLength            SMALLINT = NULL,
    @MinValue             DECIMAL (19, 4) = NULL,
    @MaxValue             DECIMAL (19, 4) = NULL,
    @ShowInDiary          BIT,
    @ShowInPublicBooking  BIT,
    @SortOrder            SMALLINT,
    @Labels               dbo.KB_TT_CultureText READONLY,
    @Options              dbo.KB_TT_FieldOption READONLY,
    @CustomFieldDefinitionId INT OUTPUT
AS
/*  Purpose : Add a business's own custom field. Labels: KB_TT_CultureText rows with TextKey 'Label'.
              Options (choice fields only): one row per option and culture.
    Tenancy : Tenant-scoped. The actor needs Business.Manage (50403 otherwise).
    Errors  : 50400 (FieldOptionsInvalid, FieldLabelRequired), 50403, 2627 on a duplicate key.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Business.Manage'))
        THROW 50403, N'Not allowed to manage this business.', 1;

    IF NOT EXISTS (SELECT 1 FROM @Labels WHERE TextKey = 'Label')
        THROW 50400, N'FieldLabelRequired', 1;

    IF (@DataType = 'Choice' AND NOT EXISTS (SELECT 1 FROM @Options)) OR (@DataType <> 'Choice' AND EXISTS (SELECT 1 FROM @Options))
        THROW 50400, N'FieldOptionsInvalid', 1;

    BEGIN TRAN;

    INSERT dbo.KB_CustomFieldDefinitions
        (TenantId, EntityType, FieldKey, DataType, IsRequired, MaxLength, MinValue, MaxValue, CountsAsAttendees,
         ShowInDiary, ShowInPublicBooking, SortOrder)
    VALUES (@TenantId, @EntityType, @FieldKey, @DataType, @IsRequired, @MaxLength, @MinValue, @MaxValue, 0,
            @ShowInDiary, @ShowInPublicBooking, @SortOrder);

    SET @CustomFieldDefinitionId = SCOPE_IDENTITY();

    INSERT dbo.KB_CustomFieldLabels (TenantId, CustomFieldDefinitionId, Culture, Label)
    SELECT @TenantId, @CustomFieldDefinitionId, Culture, LEFT(TextValue, 200) FROM @Labels WHERE TextKey = 'Label';

    INSERT dbo.KB_CustomFieldOptions (TenantId, CustomFieldDefinitionId, OptionKey, SortOrder)
    SELECT DISTINCT @TenantId, @CustomFieldDefinitionId, OptionKey, SortOrder FROM @Options;

    INSERT dbo.KB_CustomFieldOptionLabels (TenantId, CustomFieldOptionId, Culture, Label)
    SELECT @TenantId, o.CustomFieldOptionId, x.Culture, x.Label
      FROM @Options AS x
      JOIN dbo.KB_CustomFieldOptions AS o
        ON o.TenantId = @TenantId AND o.CustomFieldDefinitionId = @CustomFieldDefinitionId AND o.OptionKey = x.OptionKey;

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, 'User', 'CustomField.Created', 'CustomFieldDefinition', CAST(@CustomFieldDefinitionId AS VARCHAR (64)));

    COMMIT;
END
