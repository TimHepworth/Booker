CREATE OR ALTER PROCEDURE dbo.KB_SP_AppointmentLink_Add
    @TenantId           INT,
    @ActorUserId        BIGINT = NULL,
    @FromAppointmentId  BIGINT,
    @ToAppointmentId    BIGINT,
    @LinkKind           VARCHAR (12),
    @AppointmentLinkId  BIGINT OUTPUT
AS
/*  Purpose : Link two appointments of the business (a follow-up, a collection).
    Tenancy : Tenant-scoped. Both appointments must belong to @TenantId. Needs Appointments.Manage when there is an actor.
    Errors  : 50400 Links.KindInvalid; 50403; 50404; 2627 when they are already linked.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @ActorUserId IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Appointments.Manage'))
        THROW 50403, N'Not allowed.', 1;
    IF @LinkKind NOT IN ('FollowUp', 'Collection') OR @FromAppointmentId = @ToAppointmentId
        THROW 50400, N'Links.KindInvalid', 1;
    IF (SELECT COUNT(*) FROM dbo.KB_Appointments WHERE TenantId = @TenantId AND AppointmentId IN (@FromAppointmentId, @ToAppointmentId)) <> 2
        THROW 50404, N'Appointment not found.', 1;

    INSERT dbo.KB_AppointmentLinks (TenantId, FromAppointmentId, ToAppointmentId, LinkKind, CreatedByUserId)
    VALUES (@TenantId, @FromAppointmentId, @ToAppointmentId, @LinkKind, @ActorUserId);
    SET @AppointmentLinkId = SCOPE_IDENTITY ();
END
