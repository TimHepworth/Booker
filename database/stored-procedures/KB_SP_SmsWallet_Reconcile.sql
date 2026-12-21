CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsWallet_Reconcile
    @TenantId  INT = NULL
AS
/*  Purpose : Checks every wallet (or one) against its ledger (SMS.md §3.1): the sum of the ledger's changes, the
              balances after its latest entry and the credits held by active reservations must all equal the wallet.
              Run nightly and in tests.
    Tenancy : One business, or all (platform check).
    Result  : One row per wallet that does not agree: TenantId, AvailableCredits, ReservedCredits, LedgerAvailable,
              LedgerReserved, LastAvailableAfter, LastReservedAfter, ActiveReserved. No rows when all is well.
*/
BEGIN
    SET NOCOUNT ON;
    SELECT w.TenantId, w.AvailableCredits, w.ReservedCredits,
           ISNULL(s.LedgerAvailable, 0) AS LedgerAvailable, ISNULL(s.LedgerReserved, 0) AS LedgerReserved,
           ISNULL(l.AvailableAfter, 0) AS LastAvailableAfter, ISNULL(l.ReservedAfter, 0) AS LastReservedAfter,
           ISNULL(r.ActiveReserved, 0) AS ActiveReserved
      FROM dbo.KB_SmsWallets AS w
      OUTER APPLY (SELECT SUM(AvailableDelta) AS LedgerAvailable, SUM(ReservedDelta) AS LedgerReserved
                     FROM dbo.KB_SmsCreditTransactions AS t WHERE t.TenantId = w.TenantId) AS s
      OUTER APPLY (SELECT TOP (1) AvailableAfter, ReservedAfter FROM dbo.KB_SmsCreditTransactions AS t
                    WHERE t.TenantId = w.TenantId ORDER BY t.SmsCreditTransactionId DESC) AS l
      OUTER APPLY (SELECT SUM(CreditsReserved) AS ActiveReserved FROM dbo.KB_SmsCreditReservations AS x
                    WHERE x.TenantId = w.TenantId AND x.StatusCode = 'Active') AS r
     WHERE (@TenantId IS NULL OR w.TenantId = @TenantId)
       AND (w.AvailableCredits <> ISNULL(s.LedgerAvailable, 0) OR w.ReservedCredits <> ISNULL(s.LedgerReserved, 0)
            OR w.AvailableCredits <> ISNULL(l.AvailableAfter, 0) OR w.ReservedCredits <> ISNULL(l.ReservedAfter, 0)
            OR w.ReservedCredits <> ISNULL(r.ActiveReserved, 0));
END
