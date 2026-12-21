CREATE OR ALTER PROCEDURE dbo.KB_SP_AppointmentLink_List
    @TenantId       INT,
    @AppointmentId  BIGINT
AS
/*  Purpose : The links from and to an appointment, with the other appointment's start and status.
    Tenancy : Tenant-scoped.
    Result  : AppointmentLinkId, FromAppointmentId, ToAppointmentId, LinkKind, ToStartUtc, ToStatusCode
              (To… describes the other appointment).
*/
BEGIN
    SET NOCOUNT ON;

    SELECT l.AppointmentLinkId, l.FromAppointmentId, l.ToAppointmentId, l.LinkKind, o.StartUtc AS ToStartUtc, o.StatusCode AS ToStatusCode
      FROM dbo.KB_AppointmentLinks AS l
      JOIN dbo.KB_Appointments AS o
        ON o.TenantId = l.TenantId
       AND o.AppointmentId = CASE WHEN l.FromAppointmentId = @AppointmentId THEN l.ToAppointmentId ELSE l.FromAppointmentId END
     WHERE l.TenantId = @TenantId AND (l.FromAppointmentId = @AppointmentId OR l.ToAppointmentId = @AppointmentId)
     ORDER BY o.StartUtc, l.AppointmentLinkId;
END
