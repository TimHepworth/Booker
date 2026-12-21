CREATE OR ALTER PROCEDURE dbo.KB_SP_Customer_Get
    @TenantId             INT,
    @CustomerId           BIGINT,
    @IncludeConfidential  BIT = 0
AS
/*  Purpose : One customer with contacts, notes and service recipients. Confidential notes only when asked
              (the application decides from the user's permissions).
    Tenancy : Tenant-scoped.
    Result  : 1 customer (zero rows = not in this business); 2 contacts; 3 notes, newest first; 4 recipients.
*/
BEGIN
    SET NOCOUNT ON;

    SELECT c.CustomerId, c.PublicId, c.DisplayName, c.GivenName, c.FamilyName, c.Email, c.Phone, c.PreferredCulture, c.SmsReminders, c.EmailReminders, c.IsArchived, c.CreatedUtc, c.RowVersion, c.AddressId, a.Line1 AS AddressLine1, a.Line2 AS AddressLine2, a.City, a.Region, a.PostalCode, a.CountryCode
      FROM dbo.KB_Customers AS c
      LEFT JOIN dbo.KB_Addresses AS a ON a.TenantId = c.TenantId AND a.AddressId = c.AddressId
     WHERE c.TenantId = @TenantId AND c.CustomerId = @CustomerId;

    SELECT CustomerContactId, Kind, Label, Value
      FROM dbo.KB_CustomerContacts WHERE TenantId = @TenantId AND CustomerId = @CustomerId
     ORDER BY CustomerContactId;

    SELECT n.CustomerNoteId, n.Body, n.IsConfidential, n.CreatedUtc, n.CreatedByUserId, u.DisplayName AS CreatedByName
      FROM dbo.KB_CustomerNotes AS n
      JOIN dbo.KB_Users AS u ON u.UserId = n.CreatedByUserId
     WHERE n.TenantId = @TenantId AND n.CustomerId = @CustomerId AND (@IncludeConfidential = 1 OR n.IsConfidential = 0)
     ORDER BY n.CreatedUtc DESC, n.CustomerNoteId DESC;

    SELECT ServiceRecipientId, PublicId, RecipientTypeKey, DisplayName, IsArchived, RowVersion
      FROM dbo.KB_ServiceRecipients WHERE TenantId = @TenantId AND CustomerId = @CustomerId
     ORDER BY IsArchived, DisplayName;
END
