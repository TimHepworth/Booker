using Booker.Application.Sms;
using Booker.Domain.Exceptions;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>
/// Phase 11, the SMS credit wallet (spec §26, SMS.md §3) against SQL Server: reservations, consumption, release,
/// usage settlement and adjustments; concurrency (credits can never be overspent or double-counted), idempotency,
/// the append-only ledger, reconciliation and tenant isolation.
/// </summary>
public sealed class SmsWalletTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private StripeTestKit Kit => new(sql);

    private async Task<T> WithWalletAsync<T>(Func<SmsWalletService, Task<T>> action)
    {
        await using var scope = sql.Web.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<SmsWalletService>());
    }

    private async Task<TestOwner> OwnerWithCreditsAsync(string name, int credits)
    {
        // SMS is on every plan (spec §25): the business stays on the free plan.
        var owner = await TestData.CreateOwnerAsync(sql.Web.Services, name, planCode: null);
        if (credits > 0)
        {
            await WithWalletAsync(w => w.AdjustAsync(owner.TenantId, credits, "Test credits", owner.UserId, "seed-" + Guid.NewGuid().ToString("N"), Ct));
        }

        return owner;
    }

    private async Task AssertReconciledAsync(int tenantId) =>
        Assert.Empty(await WithWalletAsync(w => w.ReconcileAsync(tenantId, Ct)));

    private static string Ref() => "msg-" + Guid.NewGuid().ToString("N");

    [Fact]
    public async Task A_new_business_has_an_empty_wallet_and_reconciles()
    {
        var owner = await TestData.CreateOwnerAsync(sql.Web.Services, "Sms Empty", planCode: null);
        var balance = await WithWalletAsync(w => w.GetBalanceAsync(owner.TenantId, Ct));
        Assert.Equal(new SmsBalance(0, 0, 0, 0), balance);
        await Assert.ThrowsAsync<InsufficientSmsCreditException>(() => WithWalletAsync(w => w.ReserveAsync(owner.TenantId, Ref(), 1, Ct)));
        await AssertReconciledAsync(owner.TenantId);
    }

    [Fact]
    public async Task Concurrent_reservations_never_overspend()
    {
        var owner = await OwnerWithCreditsAsync("Sms Race", 100);

        // 50 messages of 3 credits each race for 100 credits: exactly 33 can be held.
        var outcomes = await Task.WhenAll(Enumerable.Range(0, 50).Select(async _ =>
        {
            try
            {
                await WithWalletAsync(w => w.ReserveAsync(owner.TenantId, Ref(), 3, Ct));
                return true;
            }
            catch (InsufficientSmsCreditException)
            {
                return false;
            }
        }));

        Assert.Equal(33, outcomes.Count(o => o));
        var balance = await WithWalletAsync(w => w.GetBalanceAsync(owner.TenantId, Ct));
        Assert.Equal(1, balance.AvailableCredits);
        Assert.Equal(99, balance.ReservedCredits);
        Assert.Equal(33, await Kit.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.KB_SmsCreditTransactions WHERE TenantId = @p0 AND Kind = 'Reserve'", owner.TenantId));
        await AssertReconciledAsync(owner.TenantId);
    }

    [Fact]
    public async Task The_same_message_reserved_many_times_at_once_is_held_once()
    {
        var owner = await OwnerWithCreditsAsync("Sms Duplicate Reserve", 20);
        var reference = Ref();

        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => WithWalletAsync(w => w.ReserveAsync(owner.TenantId, reference, 2, Ct))));

        Assert.Single(results, r => r.IsNew);
        Assert.Single(results.Select(r => r.ReservationId).Distinct());
        var balance = await WithWalletAsync(w => w.GetBalanceAsync(owner.TenantId, Ct));
        Assert.Equal((18, 2), (balance.AvailableCredits, balance.ReservedCredits));

        // The same message with a different amount is a mistake, not a new reservation.
        await Assert.ThrowsAsync<IdempotencyConflictException>(() => WithWalletAsync(w => w.ReserveAsync(owner.TenantId, reference, 3, Ct)));
        await AssertReconciledAsync(owner.TenantId);
    }

    [Fact]
    public async Task Concurrent_consumes_and_releases_of_one_reservation_settle_it_once()
    {
        var owner = await OwnerWithCreditsAsync("Sms Consume Race", 10);
        var reference = Ref();
        await WithWalletAsync(w => w.ReserveAsync(owner.TenantId, reference, 4, Ct));

        var attempts = await Task.WhenAll(Enumerable.Range(0, 20).Select(async i =>
        {
            try
            {
                var change = i % 2 == 0
                    ? await WithWalletAsync(w => w.ConsumeAsync(owner.TenantId, reference, Ct))
                    : await WithWalletAsync(w => w.ReleaseAsync(owner.TenantId, reference, null, Ct));
                return (Kind: i % 2 == 0 ? "Consume" : "Release", change.IsNew);
            }
            catch (DomainValidationException)
            {
                return (Kind: "Refused", IsNew: false);
            }
        }));

        Assert.Single(attempts, a => a.IsNew);
        var winner = attempts.Single(a => a.IsNew).Kind;
        var balance = await WithWalletAsync(w => w.GetBalanceAsync(owner.TenantId, Ct));
        Assert.Equal(0, balance.ReservedCredits);
        Assert.Equal(winner == "Consume" ? 6 : 10, balance.AvailableCredits);
        Assert.Equal(winner == "Consume" ? 4 : 0, balance.LifetimeConsumed);
        Assert.Equal(1, await Kit.ScalarAsync<int>(
            "SELECT COUNT(*) FROM dbo.KB_SmsCreditTransactions WHERE TenantId = @p0 AND Kind IN ('Consume', 'Release')", owner.TenantId));
        await AssertReconciledAsync(owner.TenantId);
    }

    [Fact]
    public async Task Consume_release_and_usage_settlement_follow_the_provider()
    {
        var owner = await OwnerWithCreditsAsync("Sms Settle", 10);
        var t = owner.TenantId;

        // Released: the credits come back; consuming it afterwards is refused.
        var released = Ref();
        await WithWalletAsync(w => w.ReserveAsync(t, released, 2, Ct));
        Assert.Equal(2, (await WithWalletAsync(w => w.ReleaseAsync(t, released, "Invalid number", Ct))).Credits);
        Assert.False((await WithWalletAsync(w => w.ReleaseAsync(t, released, null, Ct))).IsNew);
        var refused = await Assert.ThrowsAsync<DomainValidationException>(() => WithWalletAsync(w => w.ConsumeAsync(t, released, Ct)));
        Assert.Equal("Sms.ReservationReleased", refused.ReasonCode);

        // Billed fewer segments than estimated: the difference returns.
        var fewer = Ref();
        await WithWalletAsync(w => w.ReserveAsync(t, fewer, 3, Ct));
        await WithWalletAsync(w => w.ConsumeAsync(t, fewer, Ct));
        var settledFewer = await WithWalletAsync(w => w.SettleUsageAsync(t, fewer, 2, Ct));
        Assert.Equal((2, 0, 8), (settledFewer.CreditsConsumed, settledFewer.CreditsAbsorbed, settledFewer.AvailableCredits));
        Assert.False((await WithWalletAsync(w => w.SettleUsageAsync(t, fewer, 2, Ct))).IsNew);
        await Assert.ThrowsAsync<IdempotencyConflictException>(() => WithWalletAsync(w => w.SettleUsageAsync(t, fewer, 3, Ct)));

        // Billed more: the extra comes from the available balance.
        var more = Ref();
        await WithWalletAsync(w => w.ReserveAsync(t, more, 2, Ct));
        await WithWalletAsync(w => w.ConsumeAsync(t, more, Ct));
        var settledMore = await WithWalletAsync(w => w.SettleUsageAsync(t, more, 3, Ct));
        Assert.Equal((3, 0, 5), (settledMore.CreditsConsumed, settledMore.CreditsAbsorbed, settledMore.AvailableCredits));

        // Billed more than the wallet holds: the balance stops at zero and the platform absorbs the rest.
        var absorbed = Ref();
        await WithWalletAsync(w => w.ReserveAsync(t, absorbed, 4, Ct));
        await WithWalletAsync(w => w.ConsumeAsync(t, absorbed, Ct));
        var settledAbsorbed = await WithWalletAsync(w => w.SettleUsageAsync(t, absorbed, 7, Ct));
        Assert.Equal((5, 2, 0), (settledAbsorbed.CreditsConsumed, settledAbsorbed.CreditsAbsorbed, settledAbsorbed.AvailableCredits));
        Assert.Equal(1, await Kit.ScalarAsync<int>(
            "SELECT COUNT(*) FROM dbo.KB_SmsCreditTransactions WHERE TenantId = @p0 AND Kind = 'ProviderVarianceAbsorbed' AND AvailableDelta = 0", t));

        var balance = await WithWalletAsync(w => w.GetBalanceAsync(t, Ct));
        Assert.Equal(new SmsBalance(0, 0, 0, 10), balance); // adjustments are not purchases

        // A message that was not consumed cannot be settled.
        var pending = Ref();
        await WithWalletAsync(w => w.AdjustAsync(t, 1, "Top up", owner.UserId, Ref(), Ct));
        await WithWalletAsync(w => w.ReserveAsync(t, pending, 1, Ct));
        await Assert.ThrowsAsync<DomainValidationException>(() => WithWalletAsync(w => w.SettleUsageAsync(t, pending, 1, Ct)));
        await AssertReconciledAsync(t);
    }

    [Fact]
    public async Task Adjustments_are_idempotent_audited_and_never_go_below_zero()
    {
        var owner = await OwnerWithCreditsAsync("Sms Adjust", 0);
        var t = owner.TenantId;
        var key = Ref();

        var first = await WithWalletAsync(w => w.AdjustAsync(t, 25, "Goodwill", owner.UserId, key, Ct));
        var again = await WithWalletAsync(w => w.AdjustAsync(t, 25, "Goodwill", owner.UserId, key, Ct));
        Assert.True(first.IsNew);
        Assert.False(again.IsNew);
        Assert.Equal(first.TransactionId, again.TransactionId);
        Assert.Equal(25, again.AvailableCredits);
        await Assert.ThrowsAsync<IdempotencyConflictException>(() => WithWalletAsync(w => w.AdjustAsync(t, 30, "Goodwill", owner.UserId, key, Ct)));

        var tooLarge = await Assert.ThrowsAsync<DomainValidationException>(() => WithWalletAsync(w => w.AdjustAsync(t, -26, "Correction", owner.UserId, Ref(), Ct)));
        Assert.Equal("Sms.AdjustTooLarge", tooLarge.ReasonCode);
        await Assert.ThrowsAsync<DomainValidationException>(() => WithWalletAsync(w => w.AdjustAsync(t, 5, "   ", owner.UserId, Ref(), Ct)));
        await Assert.ThrowsAsync<DomainValidationException>(() => WithWalletAsync(w => w.AdjustAsync(t, 0, "Nothing", owner.UserId, Ref(), Ct)));

        Assert.Equal(15, (await WithWalletAsync(w => w.AdjustAsync(t, -10, "Correction", owner.UserId, Ref(), Ct))).AvailableCredits);
        Assert.Equal(2, await Kit.ScalarAsync<int>(
            "SELECT COUNT(*) FROM dbo.KB_AuditLogs WHERE TenantId = @p0 AND Action = 'Sms.CreditsAdjusted'", t));
        var history = await WithWalletAsync(w => w.ListTransactionsAsync(t, 10, null, Ct));
        Assert.Equal([-10, 25], history.Select(h => h.AvailableDelta));
        Assert.All(history, h => Assert.Equal("AdminAdjustment", h.Kind));
        await AssertReconciledAsync(t);
    }

    [Fact]
    public async Task The_ledger_is_append_only_and_reconciliation_catches_tampering()
    {
        var owner = await OwnerWithCreditsAsync("Sms Ledger", 10);
        var update = await Assert.ThrowsAsync<SqlException>(() =>
            Kit.ExecuteAsync("UPDATE dbo.KB_SmsCreditTransactions SET AvailableDelta = 1000 WHERE TenantId = @p0", owner.TenantId));
        Assert.Equal(50410, update.Number);
        var delete = await Assert.ThrowsAsync<SqlException>(() => Kit.ExecuteAsync("DELETE dbo.KB_SmsCreditTransactions WHERE TenantId = @p0", owner.TenantId));
        Assert.Equal(50410, delete.Number);

        // A wallet changed outside the procedures no longer agrees with its ledger.
        await Kit.ExecuteAsync("UPDATE dbo.KB_SmsWallets SET AvailableCredits = AvailableCredits + 5 WHERE TenantId = @p0", owner.TenantId);
        var mismatch = Assert.Single(await WithWalletAsync(w => w.ReconcileAsync(owner.TenantId, Ct)));
        Assert.Equal((15, 10), (mismatch.AvailableCredits, mismatch.LedgerAvailable));
        await Kit.ExecuteAsync("UPDATE dbo.KB_SmsWallets SET AvailableCredits = AvailableCredits - 5 WHERE TenantId = @p0", owner.TenantId);
        await AssertReconciledAsync(owner.TenantId);
    }

    [Fact]
    public async Task One_business_cannot_touch_another_business_credits()
    {
        var a = await OwnerWithCreditsAsync("Sms Tenant A", 10);
        var b = await OwnerWithCreditsAsync("Sms Tenant B", 10);
        var reference = Ref();
        await WithWalletAsync(w => w.ReserveAsync(a.TenantId, reference, 4, Ct));

        await Assert.ThrowsAsync<NotFoundException>(() => WithWalletAsync(w => w.ConsumeAsync(b.TenantId, reference, Ct)));
        await Assert.ThrowsAsync<NotFoundException>(() => WithWalletAsync(w => w.ReleaseAsync(b.TenantId, reference, null, Ct)));

        // The same message reference in another business is that business's own reservation.
        Assert.True((await WithWalletAsync(w => w.ReserveAsync(b.TenantId, reference, 1, Ct))).IsNew);
        Assert.Equal((6, 4), await BalanceAsync(a.TenantId));
        Assert.Equal((9, 1), await BalanceAsync(b.TenantId));
        var historyB = await WithWalletAsync(w => w.ListTransactionsAsync(b.TenantId, 50, null, Ct));
        Assert.DoesNotContain(historyB, e => e.ReservedDelta == 4);
        await AssertReconciledAsync(a.TenantId);
        await AssertReconciledAsync(b.TenantId);
    }

    [Fact]
    public async Task Expired_reservations_are_released_once()
    {
        var owner = await OwnerWithCreditsAsync("Sms Expiry", 5);
        var expired = Ref();
        var live = Ref();
        await WithWalletAsync(w => w.ReserveAsync(owner.TenantId, expired, 2, Ct));
        await WithWalletAsync(w => w.ReserveAsync(owner.TenantId, live, 1, Ct));
        await Kit.ExecuteAsync(
            "UPDATE dbo.KB_SmsCreditReservations SET ExpiresUtc = DATEADD(MINUTE, -1, SYSUTCDATETIME()) WHERE TenantId = @p0 AND Reference = @p1",
            owner.TenantId, expired);

        Assert.True(await WithWalletAsync(w => w.ReleaseExpiredAsync(1000, Ct)) >= 1);
        await WithWalletAsync(w => w.ReleaseExpiredAsync(1000, Ct));
        Assert.Equal((4, 1), await BalanceAsync(owner.TenantId));
        Assert.Equal("Released", await Kit.ScalarAsync<string>(
            "SELECT StatusCode FROM dbo.KB_SmsCreditReservations WHERE TenantId = @p0 AND Reference = @p1", owner.TenantId, expired));
        await AssertReconciledAsync(owner.TenantId);
    }

    [Fact]
    public async Task Inputs_are_checked_before_the_database()
    {
        var owner = await OwnerWithCreditsAsync("Sms Inputs", 5);
        await Assert.ThrowsAsync<DomainValidationException>(() => WithWalletAsync(w => w.ReserveAsync(owner.TenantId, "", 1, Ct)));
        await Assert.ThrowsAsync<DomainValidationException>(() => WithWalletAsync(w => w.ReserveAsync(owner.TenantId, new string('x', 101), 1, Ct)));
        await Assert.ThrowsAsync<DomainValidationException>(() => WithWalletAsync(w => w.ReserveAsync(owner.TenantId, Ref(), 0, Ct)));
        await Assert.ThrowsAsync<DomainValidationException>(() => WithWalletAsync(w => w.SettleUsageAsync(owner.TenantId, Ref(), -1, Ct)));
    }

    private async Task<(int Available, int Reserved)> BalanceAsync(int tenantId)
    {
        var balance = await WithWalletAsync(w => w.GetBalanceAsync(tenantId, Ct));
        return (balance.AvailableCredits, balance.ReservedCredits);
    }
}
