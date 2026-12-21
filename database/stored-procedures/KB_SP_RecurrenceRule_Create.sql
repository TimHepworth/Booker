CREATE OR ALTER PROCEDURE dbo.KB_SP_RecurrenceRule_Create
    @TenantId                INT,
    @ActorUserId             BIGINT = NULL,
    @Frequency               VARCHAR (12),
    @Interval                SMALLINT,
    @WeekdayMask             TINYINT = NULL,
    @DayOfMonth              TINYINT = NULL,
    @StartLocalDate          DATE,
    @StartLocalTime          TIME (0),
    @TimeZoneId              VARCHAR (64),
    @EndLocalDate            DATE = NULL,
    @OccurrenceCount         SMALLINT,
    @SchedulePeriodId        INT = NULL,
    @HorizonWeeks            SMALLINT,
    @TemplateAppointmentId   BIGINT,
    @ParentRecurrenceRuleId  BIGINT = NULL,
    @RecurrenceRuleId        BIGINT OUTPUT
AS
/*  Purpose : Store a recurrence rule (ARCHITECTURE §7.9). Occurrences are created by the application, one booking
              at a time, and attached with KB_SP_RecurrenceRule_Attach. Nothing is materialised yet.
    Tenancy : Tenant-scoped. The template appointment, period and parent rule must belong to @TenantId.
              Needs Appointments.Manage when there is an actor.
    Errors  : 50403; 50404.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @ActorUserId IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Appointments.Manage'))
        THROW 50403, N'Not allowed.', 1;
    IF NOT EXISTS (SELECT 1 FROM dbo.KB_Appointments WHERE TenantId = @TenantId AND AppointmentId = @TemplateAppointmentId)
        THROW 50404, N'Appointment not found.', 1;
    IF @SchedulePeriodId IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM dbo.KB_SchedulePeriods WHERE TenantId = @TenantId AND SchedulePeriodId = @SchedulePeriodId AND IsActive = 1)
        THROW 50404, N'Schedule period not found.', 1;
    IF @ParentRecurrenceRuleId IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM dbo.KB_AppointmentRecurrenceRules WHERE TenantId = @TenantId AND RecurrenceRuleId = @ParentRecurrenceRuleId)
        THROW 50404, N'Recurrence rule not found.', 1;

    INSERT dbo.KB_AppointmentRecurrenceRules
        (TenantId, Frequency, Interval, WeekdayMask, DayOfMonth, StartLocalDate, StartLocalTime, TimeZoneId, EndLocalDate, OccurrenceCount,
         SchedulePeriodId, HorizonWeeks, MaterialisedUntilLocalDate, TemplateAppointmentId, ParentRecurrenceRuleId, CreatedByUserId)
    VALUES
        (@TenantId, @Frequency, @Interval, @WeekdayMask, @DayOfMonth, @StartLocalDate, @StartLocalTime, @TimeZoneId, @EndLocalDate, @OccurrenceCount,
         @SchedulePeriodId, @HorizonWeeks, DATEADD (DAY, -1, @StartLocalDate), @TemplateAppointmentId, @ParentRecurrenceRuleId, @ActorUserId);
    SET @RecurrenceRuleId = SCOPE_IDENTITY ();

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId)
    VALUES (@TenantId, @ActorUserId, CASE WHEN @ActorUserId IS NULL THEN 'System' ELSE 'User' END,
            'RecurrenceRule.Create', 'RecurrenceRule', CAST(@RecurrenceRuleId AS VARCHAR (64)));
END
