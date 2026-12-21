CREATE OR ALTER PROCEDURE dbo.KB_SP_Customer_Search
    @TenantId         INT,
    @Search           NVARCHAR (200) = NULL,
    @IncludeArchived  BIT = 0,
    @PageNumber       INT = 1,
    @PageSize         INT = 50
AS
/*  Purpose : Page through the business's customers, optionally matching name, email or phone (contains).
    Tenancy : Tenant-scoped.
    Result  : 1 the page of customers; 2 one row: TotalCount.
*/
BEGIN
    SET NOCOUNT ON;

    SET @PageSize = CASE WHEN @PageSize BETWEEN 1 AND 200 THEN @PageSize ELSE 50 END;
    SET @PageNumber = CASE WHEN @PageNumber >= 1 THEN @PageNumber ELSE 1 END;
    DECLARE @Pattern NVARCHAR (210) = CASE WHEN NULLIF(LTRIM(RTRIM(@Search)), N'') IS NULL THEN NULL
        ELSE N'%' + REPLACE(REPLACE(REPLACE(LTRIM(RTRIM(@Search)), N'[', N'[[]'), N'%', N'[%]'), N'_', N'[_]') + N'%' END;

    SELECT c.CustomerId, c.PublicId, c.DisplayName, c.Email, c.Phone, c.IsArchived
      FROM dbo.KB_Customers AS c
     WHERE c.TenantId = @TenantId AND (@IncludeArchived = 1 OR c.IsArchived = 0)
       AND (@Pattern IS NULL OR c.DisplayName LIKE @Pattern OR c.Email LIKE @Pattern OR c.Phone LIKE @Pattern)
     ORDER BY c.DisplayName, c.CustomerId
    OFFSET (@PageNumber - 1) * @PageSize ROWS FETCH NEXT @PageSize ROWS ONLY
    OPTION (RECOMPILE);

    SELECT COUNT(*) AS TotalCount
      FROM dbo.KB_Customers AS c
     WHERE c.TenantId = @TenantId AND (@IncludeArchived = 1 OR c.IsArchived = 0)
       AND (@Pattern IS NULL OR c.DisplayName LIKE @Pattern OR c.Email LIKE @Pattern OR c.Phone LIKE @Pattern)
    OPTION (RECOMPILE);
END
