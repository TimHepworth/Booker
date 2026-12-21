CREATE OR ALTER PROCEDURE dbo.KB_SP_AppointmentStatus_List
AS
/*  Purpose : Platform appointment statuses with their behaviour flags, and the allowed transitions.
    Tenancy : Platform reference data (not tenant-specific).
    Result  : 1 statuses; 2 transitions (FromStatusCode, ToStatusCode).
*/
BEGIN
    SET NOCOUNT ON;

    SELECT StatusCode, BlocksCapacity, IsTerminal, IsCancellation, CountsAsAttended, IsSystem, SortOrder
      FROM dbo.KB_AppointmentStatuses ORDER BY SortOrder;

    SELECT FromStatusCode, ToStatusCode FROM dbo.KB_AppointmentStatusTransitions ORDER BY FromStatusCode, ToStatusCode;
END
