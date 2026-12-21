CREATE OR ALTER PROCEDURE dbo.KB_SP_TenantTerminology_Set
    @TenantId     INT,
    @ActorUserId  BIGINT,
    @TermKey      VARCHAR (100),
    @Culture      VARCHAR (10),
    @Singular     NVARCHAR (100) = NULL,
    @Plural       NVARCHAR (100) = NULL
AS
/*  Purpose : Save (or with null forms, remove) the business's own wording for a term in one language.
    Tenancy : Tenant-scoped. The actor needs Business.Manage (50403 otherwise).
    Errors  : 50400 TermFormsRequired, 50403.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Business.Manage'))
        THROW 50403, N'Not allowed to manage this business.', 1;

    IF (@Singular IS NULL AND @Plural IS NOT NULL) OR (@Singular IS NOT NULL AND @Plural IS NULL) OR LEN(@Singular) = 0 OR LEN(@Plural) = 0
        THROW 50400, N'TermFormsRequired', 1;

    BEGIN TRAN;

    IF @Singular IS NULL
        DELETE dbo.KB_TenantTerminology WHERE TenantId = @TenantId AND TermKey = @TermKey AND Culture = @Culture;
    ELSE
        MERGE dbo.KB_TenantTerminology AS target
        USING (SELECT @TenantId AS TenantId, @TermKey AS TermKey, @Culture AS Culture) AS source
           ON target.TenantId = source.TenantId AND target.TermKey = source.TermKey AND target.Culture = source.Culture
        WHEN MATCHED THEN UPDATE SET Singular = @Singular, Plural = @Plural, ModifiedUtc = SYSUTCDATETIME(), ModifiedByUserId = @ActorUserId
        WHEN NOT MATCHED THEN INSERT (TenantId, TermKey, Culture, Singular, Plural, ModifiedByUserId)
                              VALUES (@TenantId, @TermKey, @Culture, @Singular, @Plural, @ActorUserId);

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, 'User', 'Tenant.TerminologySet', 'Terminology', @TermKey + N'/' + @Culture);

    COMMIT;
END
