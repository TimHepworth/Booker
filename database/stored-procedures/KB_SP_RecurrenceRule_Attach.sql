CREATE OR ALTER PROCEDURE dbo.KB_SP_RecurrenceRule_Attach
    @TenantId             INT,
    @RecurrenceRuleId     BIGINT,
    @AppointmentId        BIGINT,
    @OccurrenceLocalDate  DATE
AS
/*  Purpose : Make an appointment the occurrence of a series on a local date. Used when a series is created or
              extended, when one date is booked at another time, and when "this and following" moves an occurrence
              to a new series. The unique index on (rule, date) stops two runs creating the same occurrence. A
              Conflict exception recorded for that date is cleared.
    Tenancy : Tenant-scoped. The rule and the appointment must belong to @TenantId.
    Errors  : 50404; 2601 when the date already has an occurrence.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_AppointmentRecurrenceRules WHERE TenantId = @TenantId AND RecurrenceRuleId = @RecurrenceRuleId)
        THROW 50404, N'Recurrence rule not found.', 1;

    BEGIN TRAN;

    UPDATE dbo.KB_Appointments
       SET RecurrenceRuleId = @RecurrenceRuleId, OccurrenceLocalDate = @OccurrenceLocalDate
     WHERE TenantId = @TenantId AND AppointmentId = @AppointmentId;
    IF @@ROWCOUNT = 0
        THROW 50404, N'Appointment not found.', 1;

    DELETE dbo.KB_AppointmentRecurrenceExceptions
     WHERE TenantId = @TenantId AND RecurrenceRuleId = @RecurrenceRuleId AND OriginalLocalDate = @OccurrenceLocalDate AND Kind = 'Conflict';

    COMMIT;
END
