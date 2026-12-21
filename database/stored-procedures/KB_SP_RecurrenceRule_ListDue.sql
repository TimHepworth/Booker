CREATE OR ALTER PROCEDURE dbo.KB_SP_RecurrenceRule_ListDue
    @TodayUtc  DATE,
    @MaxRows   INT = 100
AS
/*  Purpose : Active series whose created occurrences end before their horizon (today plus HorizonWeeks), oldest
              first, for the daily horizon job. The job extends each one in its own tenant.
    Tenancy : Platform (background job); returns TenantId with each rule.
    Result  : TenantId, RecurrenceRuleId.
*/
BEGIN
    SET NOCOUNT ON;

    SELECT TOP (@MaxRows) TenantId, RecurrenceRuleId
      FROM dbo.KB_AppointmentRecurrenceRules
     WHERE IsActive = 1
       AND MaterialisedUntilLocalDate < DATEADD (WEEK, HorizonWeeks, @TodayUtc)
       AND (EndLocalDate IS NULL OR MaterialisedUntilLocalDate < EndLocalDate)
     ORDER BY MaterialisedUntilLocalDate, TenantId, RecurrenceRuleId;
END
