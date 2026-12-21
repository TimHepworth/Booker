CREATE OR ALTER PROCEDURE dbo.KB_SP_TemplateVersion_Publish
    @TemplateVersionId  INT,
    @PublishedByUserId  BIGINT = NULL
AS
/*  Purpose : Publish a Draft template version. From now on it is immutable (TEMPLATE_SCHEMA §6).
              Makes it the template's current version when it is the newest published one, and makes the
              template the default for the industries it lists.
    Tenancy : Platform. Deployment and platform administration only.
    Errors  : 50404, 50410 (already published or retired).
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRAN;

    DECLARE @TemplateId INT, @Status VARCHAR (20), @VersionNumber INT, @SourceJson NVARCHAR (MAX);
    SELECT @TemplateId = TemplateId, @Status = StatusCode, @VersionNumber = VersionNumber, @SourceJson = SourceJson
      FROM dbo.KB_DiaryTemplateVersions WITH (UPDLOCK, HOLDLOCK)
     WHERE TemplateVersionId = @TemplateVersionId;

    IF @TemplateId IS NULL
        THROW 50404, N'Template version not found.', 1;
    IF @Status <> 'Draft'
        THROW 50410, N'TemplateVersionImmutable', 1;

    UPDATE dbo.KB_DiaryTemplateVersions
       SET StatusCode = 'Published', PublishedUtc = SYSUTCDATETIME(), PublishedByUserId = @PublishedByUserId
     WHERE TemplateVersionId = @TemplateVersionId;

    UPDATE t
       SET CurrentPublishedVersionId = @TemplateVersionId
      FROM dbo.KB_DiaryTemplates AS t
      LEFT JOIN dbo.KB_DiaryTemplateVersions AS cur ON cur.TemplateVersionId = t.CurrentPublishedVersionId
     WHERE t.TemplateId = @TemplateId AND (cur.TemplateVersionId IS NULL OR cur.VersionNumber < @VersionNumber);

    UPDATE dbo.KB_Industries
       SET DefaultTemplateId = @TemplateId
     WHERE Code IN (SELECT [value] COLLATE DATABASE_DEFAULT FROM OPENJSON(@SourceJson, '$.template.industries'));

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (NULL, @PublishedByUserId, CASE WHEN @PublishedByUserId IS NULL THEN 'System' ELSE 'User' END,
            'TemplateVersion.Published', 'TemplateVersion', CAST(@TemplateVersionId AS VARCHAR (64)));

    COMMIT;
END
