using Booker.Application.Sms;
using Booker.Infrastructure.Data;

namespace Booker.Infrastructure.Repositories;

/// <summary>
/// The SMS wallet (SMS.md §3). Every change is one stored procedure that locks the business's wallet row, writes an
/// immutable ledger entry under an idempotency key and updates the balances in the same transaction.
/// </summary>
public sealed class SmsWalletRepository(IDatabaseExecutor db) : ISmsWalletRepository
{
    public async Task<SmsBalance> GetBalanceAsync(int tenantId, CancellationToken cancellationToken = default) =>
        (await db.QuerySingleAsync(KbProcedures.SmsWallet.Get, r => new SmsBalance(
            r.GetInt32("AvailableCredits"), r.GetInt32("ReservedCredits"), r.GetInt32("LifetimePurchased"), r.GetInt32("LifetimeConsumed")),
            new ParameterBuilder().Int("@TenantId", tenantId), cancellationToken).ConfigureAwait(false)) ?? new SmsBalance(0, 0, 0, 0);

    public async Task<SmsReservation> ReserveAsync(int tenantId, string reference, int credits, DateTime expiresUtc, CancellationToken cancellationToken = default) =>
        (await db.QuerySingleAsync(KbProcedures.SmsWallet.Reserve, r => new SmsReservation(
            r.GetInt64("SmsCreditReservationId"), r.GetInt32("AvailableCredits"), r.GetInt32("ReservedCredits"), r.GetBoolean("IsNew")), new ParameterBuilder()
            .Int("@TenantId", tenantId).VarChar("@Reference", reference, 100).Int("@Credits", credits).DateTime2("@ExpiresUtc", expiresUtc),
            cancellationToken).ConfigureAwait(false))!;

    public async Task<SmsWalletChange> ConsumeAsync(int tenantId, string reference, CancellationToken cancellationToken = default) =>
        (await db.QuerySingleAsync(KbProcedures.SmsWallet.Consume, r => new SmsWalletChange(
            r.GetInt32("CreditsConsumed"), r.GetInt32("AvailableCredits"), r.GetInt32("ReservedCredits"), r.GetBoolean("IsNew")),
            new ParameterBuilder().Int("@TenantId", tenantId).VarChar("@Reference", reference, 100), cancellationToken).ConfigureAwait(false))!;

    public async Task<SmsWalletChange> ReleaseAsync(int tenantId, string reference, string? note, CancellationToken cancellationToken = default) =>
        (await db.QuerySingleAsync(KbProcedures.SmsWallet.Release, r => new SmsWalletChange(
            r.GetInt32("CreditsReleased"), r.GetInt32("AvailableCredits"), r.GetInt32("ReservedCredits"), r.GetBoolean("IsNew")),
            new ParameterBuilder().Int("@TenantId", tenantId).VarChar("@Reference", reference, 100).NVarChar("@Note", note, 400),
            cancellationToken).ConfigureAwait(false))!;

    public async Task<SmsUsageSettlement> SettleUsageAsync(int tenantId, string reference, int billedCredits, CancellationToken cancellationToken = default) =>
        (await db.QuerySingleAsync(KbProcedures.SmsWallet.SettleUsage, r => new SmsUsageSettlement(
            r.GetInt32("CreditsConsumed"), r.GetInt32("CreditsAbsorbed"), r.GetInt32("AvailableCredits"), r.GetInt32("ReservedCredits"), r.GetBoolean("IsNew")),
            new ParameterBuilder().Int("@TenantId", tenantId).VarChar("@Reference", reference, 100).Int("@BilledCredits", billedCredits),
            cancellationToken).ConfigureAwait(false))!;

    public async Task<SmsAdjustment> AdjustAsync(
        int tenantId, int credits, string reason, long actorUserId, string idempotencyKey, CancellationToken cancellationToken = default) =>
        (await db.QuerySingleAsync(KbProcedures.SmsWallet.Adjust, r => new SmsAdjustment(
            r.GetInt64("SmsCreditTransactionId"), r.GetInt32("AvailableCredits"), r.GetInt32("ReservedCredits"), r.GetBoolean("IsNew")), new ParameterBuilder()
            .Int("@TenantId", tenantId).Int("@Credits", credits).NVarChar("@Reason", reason, 400).BigInt("@ActorUserId", actorUserId)
            .VarChar("@IdempotencyKey", idempotencyKey, 100), cancellationToken).ConfigureAwait(false))!;

    public Task<IReadOnlyList<SmsCreditTransaction>> ListTransactionsAsync(int tenantId, int top, long? beforeId, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.SmsWallet.ListTransactions, r => new SmsCreditTransaction(
            r.GetInt64("SmsCreditTransactionId"), r.GetString("Kind"), r.GetInt32("AvailableDelta"), r.GetInt32("ReservedDelta"), r.GetInt32("AvailableAfter"),
            r.GetInt32("ReservedAfter"), r.GetNullableString("Reference"), r.GetNullableString("Note"), r.GetUtcDateTime("CreatedUtc")),
            new ParameterBuilder().Int("@TenantId", tenantId).Int("@Top", top).BigInt("@BeforeId", beforeId), cancellationToken);

    public Task<IReadOnlyList<SmsWalletMismatch>> ReconcileAsync(int? tenantId, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.SmsWallet.Reconcile, r => new SmsWalletMismatch(
            r.GetInt32("TenantId"), r.GetInt32("AvailableCredits"), r.GetInt32("ReservedCredits"), r.GetInt32("LedgerAvailable"), r.GetInt32("LedgerReserved"),
            r.GetInt32("LastAvailableAfter"), r.GetInt32("LastReservedAfter"), r.GetInt32("ActiveReserved")),
            new ParameterBuilder().Int("@TenantId", tenantId), cancellationToken);

    public async Task<int> ReleaseExpiredAsync(int batchSize, CancellationToken cancellationToken = default) =>
        await db.QuerySingleAsync(KbProcedures.SmsWallet.ReleaseExpired, r => r.GetInt32("Released"),
            new ParameterBuilder().Int("@BatchSize", batchSize), cancellationToken).ConfigureAwait(false);

    public Task<IReadOnlyList<SmsCreditPackage>> ListPackagesAsync(string currencyCode, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.SmsCreditPackage.ListAvailable, r => new SmsCreditPackage(
            r.GetString("Code"), r.GetInt32("Credits"), r.GetDecimal("Amount"), r.GetString("CurrencyCode"), r.GetBoolean("IsRecommended"), r.GetBoolean("CanBuy")),
            new ParameterBuilder().Char("@CurrencyCode", currencyCode, 3), cancellationToken);

    public Task SetPackagePriceStripeIdsAsync(string code, string currencyCode, string stripePriceId, string? stripeProductId, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.SmsCreditPackagePrice.SetStripeIds, new ParameterBuilder()
            .VarChar("@Code", code, 30).Char("@CurrencyCode", currencyCode, 3).VarChar("@StripePriceId", stripePriceId, 100)
            .VarChar("@StripeProductId", stripeProductId, 100), cancellationToken);

    public async Task<NewSmsCreditPurchase> CreatePurchaseAsync(
        int tenantId, string packageCode, string currencyCode, long? actorUserId, bool isAutomatic, CancellationToken cancellationToken = default) =>
        (await db.QuerySingleAsync(KbProcedures.SmsCreditPurchase.Create, r => new NewSmsCreditPurchase(
            r.GetInt64("SmsCreditPurchaseId"), r.GetInt32("Credits"), r.GetDecimal("Amount"), r.GetString("CurrencyCode"), r.GetNullableString("StripePriceId")),
            new ParameterBuilder().Int("@TenantId", tenantId).VarChar("@PackageCode", packageCode, 30).Char("@CurrencyCode", currencyCode, 3)
            .BigInt("@ActorUserId", actorUserId).Bit("@IsAutomatic", isAutomatic), cancellationToken).ConfigureAwait(false))!;

    public Task SetPurchaseSessionAsync(int tenantId, long purchaseId, string sessionId, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.SmsCreditPurchase.SetSession, new ParameterBuilder()
            .Int("@TenantId", tenantId).BigInt("@SmsCreditPurchaseId", purchaseId).VarChar("@StripeCheckoutSessionId", sessionId, 200), cancellationToken);

    public Task<SmsCreditPurchase?> GetPurchaseAsync(int tenantId, long purchaseId, CancellationToken cancellationToken = default) =>
        db.QuerySingleAsync(KbProcedures.SmsCreditPurchase.Get, Purchase,
            new ParameterBuilder().Int("@TenantId", tenantId).BigInt("@SmsCreditPurchaseId", purchaseId), cancellationToken);

    public Task<IReadOnlyList<SmsCreditPurchase>> ListPurchasesAsync(int tenantId, int top, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.SmsCreditPurchase.ListForTenant, Purchase, new ParameterBuilder().Int("@TenantId", tenantId).Int("@Top", top), cancellationToken);

    public async Task<SmsCreditCompletion> CompletePurchaseAsync(
        string sessionId, string? paymentIntentId, decimal? amountPaid, string? currencyCode, CancellationToken cancellationToken = default) =>
        (await db.QuerySingleAsync(KbProcedures.SmsCreditPurchase.Complete, r => new SmsCreditCompletion(
            r.GetInt32("TenantId"), r.GetInt64("SmsCreditPurchaseId"), r.GetInt32("Credits"), r.GetBoolean("IsNew")), new ParameterBuilder()
            .VarChar("@StripeCheckoutSessionId", sessionId, 200).VarChar("@StripePaymentIntentId", paymentIntentId, 100)
            .Decimal("@AmountPaid", amountPaid, 10, 2).Char("@CurrencyCode", currencyCode, 3), cancellationToken).ConfigureAwait(false))!;

    public async Task<bool> ExpirePurchaseAsync(string sessionId, CancellationToken cancellationToken = default) =>
        await db.QuerySingleAsync(KbProcedures.SmsCreditPurchase.Expire, r => r.GetBoolean("Changed"),
            new ParameterBuilder().VarChar("@StripeCheckoutSessionId", sessionId, 200), cancellationToken).ConfigureAwait(false);

    public Task<SmsCreditRefund?> ApplyRefundAsync(string paymentIntentId, decimal refundedAmount, CancellationToken cancellationToken = default) =>
        db.QuerySingleAsync(KbProcedures.SmsCreditPurchase.ApplyRefund, r => new SmsCreditRefund(
            r.GetInt32("TenantId"), r.GetInt64("SmsCreditPurchaseId"), r.GetInt32("CreditsRemoved"), r.GetInt32("Shortfall"), r.GetBoolean("IsNew")),
            new ParameterBuilder().VarChar("@StripePaymentIntentId", paymentIntentId, 100).Decimal("@RefundedAmount", refundedAmount, 10, 2), cancellationToken);

    private static SmsCreditPurchase Purchase(DbRecord r) => new(
        r.GetInt64("SmsCreditPurchaseId"), r.GetInt32("Credits"), r.GetDecimal("Amount"), r.GetString("CurrencyCode"), r.GetString("StatusCode"),
        r.GetBoolean("IsAutomatic"), r.GetNullableString("StripeCheckoutSessionId"), r.GetDecimal("RefundedAmount"), r.GetInt32("CreditsRemoved"),
        r.GetInt32("RefundShortfall"), r.GetUtcDateTime("CreatedUtc"), r.GetNullableUtcDateTime("CreditedUtc"));
}
