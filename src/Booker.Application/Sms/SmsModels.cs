namespace Booker.Application.Sms;

/// <summary>A business's SMS credit wallet (spec §26). Credits never expire and do not depend on the plan.</summary>
public sealed record SmsBalance(int AvailableCredits, int ReservedCredits, int LifetimePurchased, int LifetimeConsumed);

/// <summary>A package as stored: its quantity and its price in one currency.</summary>
public sealed record SmsCreditPackage(string Code, int Credits, decimal Amount, string CurrencyCode, bool IsRecommended, bool CanBuy);

/// <summary>A package as offered: with its price per credit and the saving against the smallest package (spec §25).</summary>
public sealed record SmsCreditOffer(
    string Code, int Credits, decimal Amount, string CurrencyCode, bool IsRecommended, bool CanBuy, decimal PricePerCredit, int SavingPercent);

/// <summary>One immutable entry in the wallet's ledger.</summary>
public sealed record SmsCreditTransaction(
    long Id, string Kind, int AvailableDelta, int ReservedDelta, int AvailableAfter, int ReservedAfter, string? Reference, string? Note, DateTime CreatedUtc);

/// <summary>A credit purchase through Stripe Checkout. Status: Pending, Paid, Expired, PartiallyRefunded or Refunded.</summary>
public sealed record SmsCreditPurchase(
    long Id, int Credits, decimal Amount, string CurrencyCode, string Status, bool IsAutomatic, string? StripeCheckoutSessionId, decimal RefundedAmount,
    int CreditsRemoved, int RefundShortfall, DateTime CreatedUtc, DateTime? CreditedUtc);

/// <summary>A purchase just recorded, before its Checkout session exists.</summary>
public sealed record NewSmsCreditPurchase(long Id, int Credits, decimal Amount, string CurrencyCode, string? StripePriceId);

/// <summary>Credits held for one message. <c>IsNew</c> is false when the same reference was already reserved.</summary>
public sealed record SmsReservation(long ReservationId, int AvailableCredits, int ReservedCredits, bool IsNew);

/// <summary>The result of consuming or releasing a reservation.</summary>
public sealed record SmsWalletChange(int Credits, int AvailableCredits, int ReservedCredits, bool IsNew);

/// <summary>
/// The provider's billed count applied to a consumed reservation: <c>CreditsConsumed</c> is what the business paid in
/// the end; <c>CreditsAbsorbed</c> is what the provider billed beyond what the wallet could cover.
/// </summary>
public sealed record SmsUsageSettlement(int CreditsConsumed, int CreditsAbsorbed, int AvailableCredits, int ReservedCredits, bool IsNew);

public sealed record SmsAdjustment(long TransactionId, int AvailableCredits, int ReservedCredits, bool IsNew);

/// <summary>A paid purchase whose credits were added (or had been already, when <c>IsNew</c> is false).</summary>
public sealed record SmsCreditCompletion(int TenantId, long PurchaseId, int Credits, bool IsNew);

/// <summary>A refund applied to a purchase: credits removed and credits that had already been used (the shortfall).</summary>
public sealed record SmsCreditRefund(int TenantId, long PurchaseId, int CreditsRemoved, int Shortfall, bool IsNew);

/// <summary>A wallet that does not agree with its ledger. Reconciliation returns none when all is well.</summary>
public sealed record SmsWalletMismatch(
    int TenantId, int AvailableCredits, int ReservedCredits, int LedgerAvailable, int LedgerReserved, int LastAvailableAfter, int LastReservedAfter,
    int ActiveReserved);

/// <summary>The SMS wallet and purchases, through stored procedures only (SMS.md §3).</summary>
public interface ISmsWalletRepository
{
    Task<SmsBalance> GetBalanceAsync(int tenantId, CancellationToken cancellationToken = default);

    Task<SmsReservation> ReserveAsync(int tenantId, string reference, int credits, DateTime expiresUtc, CancellationToken cancellationToken = default);

    Task<SmsWalletChange> ConsumeAsync(int tenantId, string reference, CancellationToken cancellationToken = default);

    Task<SmsWalletChange> ReleaseAsync(int tenantId, string reference, string? note, CancellationToken cancellationToken = default);

    Task<SmsUsageSettlement> SettleUsageAsync(int tenantId, string reference, int billedCredits, CancellationToken cancellationToken = default);

    Task<SmsAdjustment> AdjustAsync(int tenantId, int credits, string reason, long actorUserId, string idempotencyKey, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SmsCreditTransaction>> ListTransactionsAsync(int tenantId, int top, long? beforeId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SmsWalletMismatch>> ReconcileAsync(int? tenantId, CancellationToken cancellationToken = default);

    Task<int> ReleaseExpiredAsync(int batchSize, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SmsCreditPackage>> ListPackagesAsync(string currencyCode, CancellationToken cancellationToken = default);

    Task SetPackagePriceStripeIdsAsync(string code, string currencyCode, string stripePriceId, string? stripeProductId, CancellationToken cancellationToken = default);

    Task<NewSmsCreditPurchase> CreatePurchaseAsync(
        int tenantId, string packageCode, string currencyCode, long? actorUserId, bool isAutomatic, CancellationToken cancellationToken = default);

    Task SetPurchaseSessionAsync(int tenantId, long purchaseId, string sessionId, CancellationToken cancellationToken = default);

    Task<SmsCreditPurchase?> GetPurchaseAsync(int tenantId, long purchaseId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SmsCreditPurchase>> ListPurchasesAsync(int tenantId, int top, CancellationToken cancellationToken = default);

    /// <exception cref="Booker.Domain.Exceptions.NotFoundException">The session is not a Booker SMS purchase.</exception>
    Task<SmsCreditCompletion> CompletePurchaseAsync(
        string sessionId, string? paymentIntentId, decimal? amountPaid, string? currencyCode, CancellationToken cancellationToken = default);

    Task<bool> ExpirePurchaseAsync(string sessionId, CancellationToken cancellationToken = default);

    /// <returns>Null when the payment intent is not an SMS purchase.</returns>
    Task<SmsCreditRefund?> ApplyRefundAsync(string paymentIntentId, decimal refundedAmount, CancellationToken cancellationToken = default);
}
