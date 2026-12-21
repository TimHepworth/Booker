CREATE OR ALTER PROCEDURE dbo.KB_SP_RecurrenceException_Set
    @TenantId           INT,
    @ActorUserId        BIGINT = NULL,
    @RecurrenceRuleId   BIGINT,
    @OriginalLocalDate  DATE,
    @Kind               VARCHAR (10) = NULL,
    @ReasonCode         VARCHAR (100) = NULL
AS
/*  Purpose : Record why a date of a series has no appointment (Skipped, Cancelled, or Conflict with the reason it
              could not be booked), replacing any earlier exception for that date. A null @Kind removes it, so the
              horizon job may try the date again.
    Tenancy : Tenant-scoped. Needs Appointments.Manage when there is an actor.
    Errors  : 50400 Recurrence.ExceptionInvalid; 50403; 50404.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @ActorUserId IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Appointments.Manage'))
        THROW 50403, N'Not allowed.', 1;
    IF @Kind IS NOT NULL AND @Kind NOT IN ('Skipped', 'Cancelled', 'Conflict')
        THROW 50400, N'Recurrence.ExceptionInvalid', 1;
    IF NOT EXISTS (SELECT 1 FROM dbo.KB_AppointmentRecurrenceRules WHERE TenantId = @TenantId AND RecurrenceRuleId = @RecurrenceRuleId)
        THROW 50404, N'Recurrence rule not found.', 1;

    BEGIN TRAN;

    DELETE dbo.KB_AppointmentRecurrenceExceptions
     WHERE TenantId = @TenantId AND RecurrenceRuleId = @RecurrenceRuleId AND OriginalLocalDate = @OriginalLocalDate;

    IF @Kind IS NOT NULL
        INSERT dbo.KB_AppointmentRecurrenceExceptions (TenantId, RecurrenceRuleId, OriginalLocalDate, Kind, ReasonCode)
        VALUES (@TenantId, @RecurrenceRuleId, @OriginalLocalDate, @Kind, @ReasonCode);

    COMMIT;
END
