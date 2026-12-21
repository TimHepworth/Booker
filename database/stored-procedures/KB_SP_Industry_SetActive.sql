CREATE OR ALTER PROCEDURE dbo.KB_SP_Industry_SetActive
    @Code         VARCHAR (50),
    @IsActive     BIT,
    @ActorUserId  BIGINT
AS
/*  Purpose : Offers an industry to new businesses, or stops offering it. Businesses already using it are not
              affected. Audited.
    Tenancy : Platform (administrators only).
    Errors  : 50404 industry not found.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRAN;
    UPDATE dbo.KB_Industries SET IsActive = @IsActive WHERE Code = @Code;
    IF @@ROWCOUNT = 0
        THROW 50404, N'Industry not found.', 1;
    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (NULL, @ActorUserId, 'PlatformAdmin', CASE WHEN @IsActive = 1 THEN 'Industry.Activated' ELSE 'Industry.Deactivated' END, 'Industry', @Code);
    COMMIT;
END
