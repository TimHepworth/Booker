using Booker.Application.Payments;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>
/// Phase 15, Stripe reconciliation (KB_SP_PaymentReconciliation_Check): each kind of disagreement between what Stripe
/// paid and what Booker did about it is reported, by rule, for the right business only. The broken records are
/// written with test-only SQL, since the application's own procedures never leave them in these states; the real
/// payment, refund and SMS purchase flows end with an empty check (StripePaymentTests, SmsCreditPurchaseTests).
/// </summary>
public sealed class PaymentReconciliationTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private StripeTestKit Kit => new(sql);

    private async Task<IReadOnlyList<ReconciliationIssue>> CheckAsync(int? tenantId)
    {
        using var scope = sql.Web.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<PaymentReconciliationService>().CheckAsync(tenantId, Ct);
    }

    [Fact]
    public async Task Every_kind_of_disagreement_is_reported_for_its_own_business_only()
    {
        var kit = Kit;
        var world = await BookingWorld.CreateAsync(sql.Web.Services, "Reconcile", Ct);
        var other = await BookingWorld.CreateAsync(sql.Web.Services, "Reconcile Other", Ct);
        var tenant = world.Owner.TenantId;
        Assert.Empty(await CheckAsync(tenant));

        var staff = await world.StaffAsync("Sam", Ct);
        var service = await world.ServiceAsync("Cut", 60, Ct, staffIds: [staff]);
        var customer = await world.CustomerAsync("Casey", Ct);
        long appointment;
        using (var scope = sql.Web.Services.CreateScope())
        {
            appointment = (await BookingWorld.Engine(scope).CreateAsync(world.Request(BookingWorld.At(10), service, customer), Ct)).AppointmentId;
        }

        var unique = Guid.NewGuid().ToString("N")[..12];

        // A checkout marked paid with no payment, and one still pending two hours after it expired.
        await kit.ExecuteAsync("""
            INSERT dbo.KB_PaymentCheckouts (TenantId, AppointmentId, CustomerId, Kind, Amount, CurrencyCode, StripeAccountId, StripePaymentIntentId, StatusCode, ExpiresUtc)
            VALUES (@p0, @p1, @p2, 'Deposit', 20, 'GBP', 'acct_x', @p3, 'Paid', DATEADD(HOUR, 1, SYSUTCDATETIME())),
                   (@p0, @p1, @p2, 'Deposit', 20, 'GBP', 'acct_x', NULL, 'Pending', DATEADD(HOUR, -2, SYSUTCDATETIME()))
            """, tenant, appointment, customer, "pi_paid_" + unique);

        // A payment whose refunded amount has no refunds behind it (and so the wrong status too), and a payment that
        // agrees with its one succeeded refund.
        await kit.ExecuteAsync("""
            INSERT dbo.KB_AppointmentPayments (TenantId, AppointmentId, Kind, Amount, RefundedAmount, CurrencyCode, StripeAccountId, StripePaymentIntentId, StatusCode, PaidUtc)
            VALUES (@p0, @p1, 'Deposit', 20, 5, 'GBP', 'acct_x', @p2, 'Succeeded', SYSUTCDATETIME()),
                   (@p0, @p1, 'Deposit', 20, 10, 'GBP', 'acct_x', @p3, 'PartiallyRefunded', SYSUTCDATETIME());
            INSERT dbo.KB_PaymentRefunds (TenantId, AppointmentPaymentId, Amount, StripeRefundId, StatusCode)
            SELECT TenantId, AppointmentPaymentId, 10, @p4, 'Succeeded' FROM dbo.KB_AppointmentPayments WHERE StripePaymentIntentId = @p3;
            """, tenant, appointment, "pi_bad_" + unique, "pi_good_" + unique, "re_" + unique);

        // SMS purchases: paid but never credited, credited twice, credited while pending, credits removed without a
        // ledger entry, and one pending for two days.
        var package = await kit.ScalarAsync<short>("SELECT TOP (1) SmsCreditPackageId FROM dbo.KB_SmsCreditPackages ORDER BY SmsCreditPackageId");
        var price = await kit.ScalarAsync<int>("SELECT TOP (1) SmsCreditPackagePriceId FROM dbo.KB_SmsCreditPackagePrices WHERE SmsCreditPackageId = @p0", package);
        await kit.ExecuteAsync("""
            INSERT dbo.KB_SmsCreditPurchases (TenantId, SmsCreditPackageId, SmsCreditPackagePriceId, Credits, Amount, CurrencyCode, StripePriceId, StatusCode, CreditsRemoved, CreatedUtc)
            VALUES (@p0, @p1, @p2, 100, 5, 'GBP', 'price_x', 'Paid', 0, SYSUTCDATETIME()),
                   (@p0, @p1, @p2, 100, 5, 'GBP', 'price_x', 'Paid', 0, SYSUTCDATETIME()),
                   (@p0, @p1, @p2, 100, 5, 'GBP', 'price_x', 'Pending', 0, SYSUTCDATETIME()),
                   (@p0, @p1, @p2, 100, 5, 'GBP', 'price_x', 'Refunded', 40, SYSUTCDATETIME()),
                   (@p0, @p1, @p2, 100, 5, 'GBP', 'price_x', 'Pending', 0, DATEADD(DAY, -2, SYSUTCDATETIME()));
            """, tenant, package, price);
        var purchases = new List<long>();
        for (var i = 0; i < 5; i++)
        {
            purchases.Add(await kit.ScalarAsync<long>(
                "SELECT SmsCreditPurchaseId FROM dbo.KB_SmsCreditPurchases WHERE TenantId = @p0 ORDER BY SmsCreditPurchaseId OFFSET @p1 ROWS FETCH NEXT 1 ROWS ONLY", tenant, i));
        }

        await kit.ExecuteAsync("""
            INSERT dbo.KB_SmsCreditTransactions (TenantId, Kind, AvailableDelta, ReservedDelta, AvailableAfter, ReservedAfter, IdempotencyKey, Reference)
            VALUES (@p0, 'Purchase', 100, 0, 100, 0, 'test:a', @p1),
                   (@p0, 'Purchase', 100, 0, 200, 0, 'test:b', @p1),
                   (@p0, 'Purchase', 100, 0, 300, 0, 'test:c', @p2),
                   (@p0, 'Purchase', 100, 0, 400, 0, 'test:d', @p3);
            """, tenant, purchases[1].ToString(System.Globalization.CultureInfo.InvariantCulture),
            purchases[2].ToString(System.Globalization.CultureInfo.InvariantCulture), purchases[3].ToString(System.Globalization.CultureInfo.InvariantCulture));

        // An invoice marked paid for less than was due, and a Stripe event that failed every attempt.
        await kit.ExecuteAsync("""
            INSERT dbo.KB_BillingInvoices (TenantId, StripeInvoiceId, StatusCode, AmountDue, AmountPaid, CurrencyCode, InvoiceCreatedUtc)
            VALUES (@p0, @p1, 'paid', 30, 20, 'GBP', SYSUTCDATETIME());
            INSERT dbo.KB_StripeWebhookEvents (StripeEventId, Endpoint, EventType, EventCreatedUtc, ProcessingStatus, Attempts)
            VALUES (@p2, 'Platform', 'invoice.paid', SYSUTCDATETIME(), 'Dead', 8);
            """, tenant, "in_" + unique, "evt_dead_" + unique);

        var issues = await CheckAsync(tenant);
        string[] expected =
        [
            "Checkout.PaidWithoutPayment", "Checkout.StuckPending", "Invoice.PaidShort", "Payment.RefundTotalMismatch", "Payment.StatusMismatch",
            "SmsPurchase.CreditDuplicated", "SmsPurchase.CreditMissing", "SmsPurchase.CreditedUnpaid", "SmsPurchase.RefundMismatch", "SmsPurchase.StuckPending",
        ];
        Assert.Equal(expected, issues.Select(i => i.RuleCode).Order(StringComparer.Ordinal));
        Assert.All(issues, i => Assert.Equal(tenant, i.TenantId));
        Assert.Equal(purchases[0].ToString(System.Globalization.CultureInfo.InvariantCulture), issues.Single(i => i.RuleCode == "SmsPurchase.CreditMissing").EntityId);
        Assert.Equal(purchases[1].ToString(System.Globalization.CultureInfo.InvariantCulture), issues.Single(i => i.RuleCode == "SmsPurchase.CreditDuplicated").EntityId);
        Assert.Equal("5.00 <> 0.00", issues.Single(i => i.RuleCode == "Payment.RefundTotalMismatch").Detail);

        // The other business is clean; the dead event shows only in the platform-wide check, with no business.
        Assert.Empty(await CheckAsync(other.Owner.TenantId));
        var platform = await CheckAsync(null);
        Assert.Contains(platform, i => i.RuleCode == "Webhook.Dead" && i.EntityId == "evt_dead_" + unique && i.TenantId is null);
        Assert.Contains(platform, i => i.RuleCode == "Invoice.PaidShort" && i.TenantId == tenant);
    }

    [Fact]
    public async Task The_admin_reconciliation_page_lists_problems_and_says_so_when_everything_agrees()
    {
        var admin = await TestData.CreateOwnerAsync(sql.Web.Services, "Reconcile Admin", planCode: null);
        using (var scope = sql.Web.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<Application.Administration.IAdministrationRepository>()
                .GrantPlatformAdministratorAsync(admin.Email.ToUpperInvariant(), Ct);
        }

        var unique = "evt_dead_page_" + Guid.NewGuid().ToString("N")[..10];
        await Kit.ExecuteAsync("""
            INSERT dbo.KB_StripeWebhookEvents (StripeEventId, Endpoint, EventType, EventCreatedUtc, ProcessingStatus, Attempts)
            VALUES (@p0, 'Platform', 'invoice.paid', SYSUTCDATETIME(), 'Dead', 8);
            """, unique);

        using var client = new WebClient(sql.Web);
        await client.LoginAsync(admin.Email, TestData.Password);
        var html = await client.GetHtmlAsync("/admin/reconciliation");
        Assert.Contains("data-kb-reconciliation-issue=\"Webhook.Dead\"", html, StringComparison.Ordinal);
        Assert.Contains(unique, html, StringComparison.Ordinal);
        Assert.Contains("Stripe event failed every attempt", html, StringComparison.Ordinal);
        Assert.Contains("data-kb-admin-nav=\"reconciliation\"", html, StringComparison.Ordinal);

        // Business owners cannot open it.
        var owner = await TestData.CreateOwnerAsync(sql.Web.Services, "Reconcile Outsider");
        using var outsider = new WebClient(sql.Web);
        await outsider.LoginAsync(owner.Email, TestData.Password);
        using var refused = await outsider.Http.GetAsync(new Uri("/admin/reconciliation", UriKind.Relative), Ct);
        Assert.Equal(System.Net.HttpStatusCode.Redirect, refused.StatusCode);
        Assert.Contains("/access-denied", refused.Headers.Location!.OriginalString, StringComparison.Ordinal);
    }
}
