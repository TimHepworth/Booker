CREATE OR ALTER PROCEDURE dbo.KB_SP_SchedulePeriod_List
    @TenantId  INT
AS
/*  Purpose : The business's schedule periods (terms, seasons, courses) by start date.
    Tenancy : Tenant-scoped.
    Result  : Periods.
*/
BEGIN
    SET NOCOUNT ON;

    SELECT SchedulePeriodId, Name, Kind, StartLocalDate, EndLocalDate, IsActive, RowVersion
      FROM dbo.KB_SchedulePeriods WHERE TenantId = @TenantId ORDER BY StartLocalDate, SchedulePeriodId;
END
