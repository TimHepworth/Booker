CREATE OR ALTER PROCEDURE dbo.KB_SP_CustomFieldValue_Set
    @TenantId                 INT,
    @CustomFieldDefinitionId  INT,
    @EntityId                 BIGINT,
    @ValueText                NVARCHAR (4000) = NULL,
    @ValueNumber              DECIMAL (19, 4) = NULL,
    @ValueDate                DATE = NULL,
    @ValueBit                 BIT = NULL,
    @OptionKey                VARCHAR (50) = NULL
AS
/*  Purpose : Save one custom field value for an entity (or remove it when every value is null). The value
              must match the field's data type and rules. Called as part of saving the owning entity.
    Tenancy : Tenant-scoped. @TenantId comes from the server-side tenant context only; the definition must
              belong to the same business (50404 otherwise).
    Errors  : 50400 (FieldValueTypeMismatch, FieldValueTooLong, FieldValueOutOfRange, FieldOptionUnknown), 50404.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @DataType VARCHAR (20), @MaxLength SMALLINT, @MinValue DECIMAL (19, 4), @MaxValue DECIMAL (19, 4);
    SELECT @DataType = DataType, @MaxLength = MaxLength, @MinValue = MinValue, @MaxValue = MaxValue
      FROM dbo.KB_CustomFieldDefinitions
     WHERE TenantId = @TenantId AND CustomFieldDefinitionId = @CustomFieldDefinitionId AND IsActive = 1;

    IF @DataType IS NULL
        THROW 50404, N'Custom field not found.', 1;

    DECLARE @Supplied INT = (CASE WHEN @ValueText IS NULL THEN 0 ELSE 1 END) + (CASE WHEN @ValueNumber IS NULL THEN 0 ELSE 1 END)
                          + (CASE WHEN @ValueDate IS NULL THEN 0 ELSE 1 END) + (CASE WHEN @ValueBit IS NULL THEN 0 ELSE 1 END)
                          + (CASE WHEN @OptionKey IS NULL THEN 0 ELSE 1 END);

    IF @Supplied = 0
    BEGIN
        DELETE dbo.KB_CustomFieldValues WHERE TenantId = @TenantId AND CustomFieldDefinitionId = @CustomFieldDefinitionId AND EntityId = @EntityId;
        RETURN;
    END

    IF @Supplied > 1
       OR (@DataType IN ('Text', 'MultilineText') AND @ValueText IS NULL)
       OR (@DataType = 'Number' AND @ValueNumber IS NULL)
       OR (@DataType = 'Date' AND @ValueDate IS NULL)
       OR (@DataType = 'Boolean' AND @ValueBit IS NULL)
       OR (@DataType = 'Choice' AND @OptionKey IS NULL)
        THROW 50400, N'FieldValueTypeMismatch', 1;

    IF @MaxLength IS NOT NULL AND LEN(@ValueText) > @MaxLength
        THROW 50400, N'FieldValueTooLong', 1;

    IF (@MinValue IS NOT NULL AND @ValueNumber < @MinValue) OR (@MaxValue IS NOT NULL AND @ValueNumber > @MaxValue)
        THROW 50400, N'FieldValueOutOfRange', 1;

    DECLARE @OptionId INT = NULL;
    IF @OptionKey IS NOT NULL
    BEGIN
        SELECT @OptionId = CustomFieldOptionId FROM dbo.KB_CustomFieldOptions
         WHERE TenantId = @TenantId AND CustomFieldDefinitionId = @CustomFieldDefinitionId AND OptionKey = @OptionKey AND IsActive = 1;
        IF @OptionId IS NULL
            THROW 50400, N'FieldOptionUnknown', 1;
    END

    MERGE dbo.KB_CustomFieldValues WITH (HOLDLOCK) AS target
    USING (SELECT @TenantId AS TenantId, @CustomFieldDefinitionId AS CustomFieldDefinitionId, @EntityId AS EntityId) AS source
       ON target.TenantId = source.TenantId AND target.CustomFieldDefinitionId = source.CustomFieldDefinitionId AND target.EntityId = source.EntityId
    WHEN MATCHED THEN UPDATE SET ValueText = @ValueText, ValueNumber = @ValueNumber, ValueDate = @ValueDate, ValueBit = @ValueBit,
                                 CustomFieldOptionId = @OptionId, ModifiedUtc = SYSUTCDATETIME()
    WHEN NOT MATCHED THEN INSERT (TenantId, CustomFieldDefinitionId, EntityId, ValueText, ValueNumber, ValueDate, ValueBit, CustomFieldOptionId)
                          VALUES (@TenantId, @CustomFieldDefinitionId, @EntityId, @ValueText, @ValueNumber, @ValueDate, @ValueBit, @OptionId);
END
