CREATE OR ALTER PROCEDURE dbo.KB_SP_RecurrenceRule_End
    @TenantId          INT,
    @ActorUserId       BIGINT = NULL,
    @RecurrenceRuleId  BIGINT,
    @LastLocalDate     DATE = NULL
AS
/*  Purpose : End a series after @LastLocalDate ("cancel this and following", or the old half of a split series).
              No date (or one before the series starts) switches the series off entirely. Appointments already
              created are not touched here; the application cancels them through the booking engine.
    Tenancy : Tenant-scoped. Needs Appointments.Manage when there is an actor.
    Errors  : 50403; 50404.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @ActorUserId IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Appointments.Manage'))
        THROW 50403, N'Not allowed.', 1;

    UPDATE dbo.KB_AppointmentRecurrenceRules
       SET EndLocalDate = CASE WHEN @LastLocalDate IS NULL OR @LastLocalDate < StartLocalDate THEN StartLocalDate ELSE @LastLocalDate END,
           IsActive = CASE WHEN @LastLocalDate IS NULL OR @LastLocalDate < StartLocalDate OR @LastLocalDate <= MaterialisedUntilLocalDate THEN 0 ELSE IsActive END
     WHERE TenantId = @TenantId AND RecurrenceRuleId = @RecurrenceRuleId;
    IF @@ROWCOUNT = 0
        THROW 50404, N'Recurrence rule not found.', 1;

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, CASE WHEN @ActorUserId IS NULL THEN 'System' ELSE 'User' END,
            'RecurrenceRule.End', 'RecurrenceRule', CAST(@RecurrenceRuleId AS VARCHAR (64)));
END
