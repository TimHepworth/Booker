CREATE OR ALTER PROCEDURE dbo.KB_SP_RecurrenceRule_Get
    @TenantId          INT,
    @RecurrenceRuleId  BIGINT
AS
/*  Purpose : A recurrence rule with its occurrences and exceptions.
    Tenancy : Tenant-scoped.
    Result  : 1 the rule (zero rows = not in this business); 2 occurrences by date; 3 exceptions by date.
*/
BEGIN
    SET NOCOUNT ON;

    SELECT RecurrenceRuleId, Frequency, Interval, WeekdayMask, DayOfMonth, StartLocalDate, StartLocalTime, TimeZoneId, EndLocalDate,
           OccurrenceCount, SchedulePeriodId, HorizonWeeks, MaterialisedUntilLocalDate, TemplateAppointmentId, ParentRecurrenceRuleId, IsActive
      FROM dbo.KB_AppointmentRecurrenceRules
     WHERE TenantId = @TenantId AND RecurrenceRuleId = @RecurrenceRuleId;

    SELECT AppointmentId, OccurrenceLocalDate, StartUtc, StatusCode
      FROM dbo.KB_Appointments
     WHERE TenantId = @TenantId AND RecurrenceRuleId = @RecurrenceRuleId
     ORDER BY OccurrenceLocalDate;

    SELECT OriginalLocalDate, Kind, ReasonCode
      FROM dbo.KB_AppointmentRecurrenceExceptions
     WHERE TenantId = @TenantId AND RecurrenceRuleId = @RecurrenceRuleId
     ORDER BY OriginalLocalDate;
END
