CREATE OR ALTER PROCEDURE dbo.KB_SP_TemplateVersion_Retire
    @TemplateVersionId  INT,
    @RetiredByUserId    BIGINT = NULL
AS
/*  Purpose : Retire a published version so no new business can choose it. Businesses already pinned to it keep
              working; their appointments are self-contained. The template's current version falls back to the
              newest remaining published version.
    Tenancy : Platform.
    Errors  : 50404, 50410 (not published).
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRAN;

    DECLARE @TemplateId INT, @Status VARCHAR (20);
    SELECT @TemplateId = TemplateId, @Status = StatusCode
      FROM dbo.KB_DiaryTemplateVersions WITH (UPDLOCK, HOLDLOCK)
     WHERE TemplateVersionId = @TemplateVersionId;

    IF @TemplateId IS NULL
        THROW 50404, N'Template version not found.', 1;
    IF @Status <> 'Published'
        THROW 50410, N'TemplateVersionNotPublished', 1;

    UPDATE dbo.KB_DiaryTemplateVersions
       SET StatusCode = 'Retired', RetiredUtc = SYSUTCDATETIME()
     WHERE TemplateVersionId = @TemplateVersionId;

    UPDATE dbo.KB_DiaryTemplates
       SET CurrentPublishedVersionId = (SELECT TOP (1) TemplateVersionId FROM dbo.KB_DiaryTemplateVersions
                                         WHERE TemplateId = @TemplateId AND StatusCode = 'Published'
                                         ORDER BY VersionNumber DESC)
     WHERE TemplateId = @TemplateId AND CurrentPublishedVersionId = @TemplateVersionId;

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (NULL, @RetiredByUserId, CASE WHEN @RetiredByUserId IS NULL THEN 'System' ELSE 'User' END,
            'TemplateVersion.Retired', 'TemplateVersion', CAST(@TemplateVersionId AS VARCHAR (64)));

    COMMIT;
END
