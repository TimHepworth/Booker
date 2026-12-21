using Booker.Domain.Exceptions;
using Microsoft.Extensions.Options;

namespace Booker.Application.Sms;

/// <summary>SMS settings (SMS.md).</summary>
public sealed class SmsOptions
{
    public const string Section = "Sms";

    /// <summary>How long credits stay held for a message that is neither sent nor given up before they return.</summary>
    public int ReservationMinutes { get; set; } = 60;
}

/// <summary>
/// The business's SMS credit wallet (spec §26, SMS.md §3): reserve credits before a message is sent, consume them
/// once the provider accepts it, release them if it is not sent, and settle the provider's billed count. Every
/// operation is atomic and idempotent in its stored procedure; the balance can never go negative.
/// </summary>
public sealed class SmsWalletService(ISmsWalletRepository repository, TimeProvider clock, IOptions<SmsOptions> options)
{
    public const int MaxReferenceLength = 100;

    public Task<SmsBalance> GetBalanceAsync(int tenantId, CancellationToken cancellationToken = default) =>
        repository.GetBalanceAsync(tenantId, cancellationToken);

    public Task<IReadOnlyList<SmsCreditTransaction>> ListTransactionsAsync(int tenantId, int top = 50, long? beforeId = null, CancellationToken cancellationToken = default) =>
        repository.ListTransactionsAsync(tenantId, Math.Clamp(top, 1, 200), beforeId, cancellationToken);

    /// <summary>Holds <paramref name="credits"/> for the message <paramref name="reference"/>.</summary>
    /// <exception cref="InsufficientSmsCreditException">Too few credits are available.</exception>
    /// <exception cref="IdempotencyConflictException">The reference was already reserved for another amount.</exception>
    public Task<SmsReservation> ReserveAsync(int tenantId, string reference, int credits, CancellationToken cancellationToken = default)
    {
        CheckReference(reference);
        if (credits <= 0)
        {
            throw new DomainValidationException("Sms.CreditsInvalid");
        }

        var expires = clock.GetUtcNow().UtcDateTime.AddMinutes(Math.Max(1, options.Value.ReservationMinutes));
        return repository.ReserveAsync(tenantId, reference, credits, expires, cancellationToken);
    }

    /// <summary>The provider accepted the message: its reserved credits are spent.</summary>
    public Task<SmsWalletChange> ConsumeAsync(int tenantId, string reference, CancellationToken cancellationToken = default)
    {
        CheckReference(reference);
        return repository.ConsumeAsync(tenantId, reference, cancellationToken);
    }

    /// <summary>The message was not sent: its reserved credits return to the available balance.</summary>
    public Task<SmsWalletChange> ReleaseAsync(int tenantId, string reference, string? note = null, CancellationToken cancellationToken = default)
    {
        CheckReference(reference);
        return repository.ReleaseAsync(tenantId, reference, Trim(note), cancellationToken);
    }

    /// <summary>The provider reports what it billed for a consumed message (SMS.md §4.3).</summary>
    public Task<SmsUsageSettlement> SettleUsageAsync(int tenantId, string reference, int billedCredits, CancellationToken cancellationToken = default)
    {
        CheckReference(reference);
        if (billedCredits < 0)
        {
            throw new DomainValidationException("Sms.CreditsInvalid");
        }

        return repository.SettleUsageAsync(tenantId, reference, billedCredits, cancellationToken);
    }

    /// <summary>
    /// A platform administrator's correction, with a reason, audited. The same key repeated changes nothing. A
    /// deduction larger than the available balance is refused.
    /// </summary>
    public Task<SmsAdjustment> AdjustAsync(
        int tenantId, int credits, string reason, long actorUserId, string idempotencyKey, CancellationToken cancellationToken = default)
    {
        if (credits == 0)
        {
            throw new DomainValidationException("Sms.AdjustInvalid");
        }

        var trimmed = Trim(reason) ?? throw new DomainValidationException("Sms.ReasonRequired");
        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > MaxReferenceLength)
        {
            throw new DomainValidationException("Sms.ReferenceInvalid");
        }

        return repository.AdjustAsync(tenantId, credits, trimmed, actorUserId, idempotencyKey, cancellationToken);
    }

    /// <summary>Wallets that do not agree with their ledger: none when all is well.</summary>
    public Task<IReadOnlyList<SmsWalletMismatch>> ReconcileAsync(int? tenantId = null, CancellationToken cancellationToken = default) =>
        repository.ReconcileAsync(tenantId, cancellationToken);

    /// <summary>Returns the credits of reservations that were never consumed or released before they expired.</summary>
    public Task<int> ReleaseExpiredAsync(int batchSize = 100, CancellationToken cancellationToken = default) =>
        repository.ReleaseExpiredAsync(batchSize, cancellationToken);

    private static void CheckReference(string reference)
    {
        if (string.IsNullOrWhiteSpace(reference) || reference.Length > MaxReferenceLength)
        {
            throw new DomainValidationException("Sms.ReferenceInvalid");
        }
    }

    private static string? Trim(string? text)
    {
        var trimmed = text?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed.Length > 400 ? trimmed[..400] : trimmed;
    }
}
