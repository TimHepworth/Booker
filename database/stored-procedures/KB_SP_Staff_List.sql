CREATE OR ALTER PROCEDURE dbo.KB_SP_Staff_List
    @TenantId         INT,
    @IncludeInactive  BIT = 0
AS
/*  Purpose : The staff directory.
    Tenancy : Tenant-scoped.
*/
BEGIN
    SET NOCOUNT ON;

    SELECT StaffId, PublicId, UserId, DisplayName, Email, Phone, ColourKey, IsBookable, IsActive, SortOrder, RowVersion
      FROM dbo.KB_Staff
     WHERE TenantId = @TenantId AND (@IncludeInactive = 1 OR IsActive = 1)
     ORDER BY SortOrder, DisplayName;
END
