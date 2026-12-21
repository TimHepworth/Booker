CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsWallet_ListForAdmin
    @SinceUtc  DATETIME2 (0),
    @Take      INT = 100
AS
/*  Purpose : SMS credit usage by business (spec §32): balances, lifetime totals and messages sent since @SinceUtc,
              most active first.
    Tenancy : Platform (administrators only).
*/
BEGIN
    SET NOCOUNT ON;
    SELECT TOP (@Take) w.TenantId, t.DisplayName AS BusinessName, w.AvailableCredits, w.ReservedCredits, w.LifetimePurchased,
           w.LifetimeConsumed, ISNULL(m.Messages, 0) AS MessagesSince, ISNULL(m.Segments, 0) AS SegmentsSince
      FROM dbo.KB_SmsWallets AS w
      JOIN dbo.KB_Tenants AS t ON t.TenantId = w.TenantId
      OUTER APPLY (SELECT COUNT(*) AS Messages, SUM(x.SegmentsBilled) AS Segments FROM dbo.KB_SmsMessages AS x
                    WHERE x.TenantId = w.TenantId AND x.CreatedUtc >= @SinceUtc) AS m
     ORDER BY ISNULL(m.Messages, 0) DESC, w.LifetimeConsumed DESC, w.TenantId;
END
