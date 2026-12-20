CREATE OR ALTER PROCEDURE dbo.KB_SP_AuditLog_Write
    @TenantId     INT,
    @ActorUserId  BIGINT,
    @ActorKind    VARCHAR (20),
    @Action       VARCHAR (100),
    @EntityType   VARCHAR (100),
    @EntityId     VARCHAR (64),
    @DetailsJson  NVARCHAR (MAX)
AS
/*  Purpose : Write an application-level audit entry (sign-in, business switch, etc.). */
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId, DetailsJson)
    VALUES (@TenantId, @ActorUserId, @ActorKind, @Action, @EntityType, @EntityId, @DetailsJson);
END
