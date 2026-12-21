CREATE OR ALTER PROCEDURE dbo.KB_SP_RecurrenceRule_SetMaterialised
    @TenantId          INT,
    @RecurrenceRuleId  BIGINT,
    @UntilLocalDate    DATE,
    @Complete          BIT
AS
/*  Purpose : Record how far a series has been created. A complete series (no dates left) is switched off, so the
              horizon job no longer visits it.
    Tenancy : Tenant-scoped.
    Errors  : 50404.
*/
BEGIN
    SET NOCOUNT ON;

    UPDATE dbo.KB_AppointmentRecurrenceRules
       SET MaterialisedUntilLocalDate = CASE WHEN @UntilLocalDate > MaterialisedUntilLocalDate THEN @UntilLocalDate ELSE MaterialisedUntilLocalDate END,
           IsActive = CASE WHEN @Complete = 1 THEN 0 ELSE IsActive END
     WHERE TenantId = @TenantId AND RecurrenceRuleId = @RecurrenceRuleId;
    IF @@ROWCOUNT = 0
        THROW 50404, N'Recurrence rule not found.', 1;
END
