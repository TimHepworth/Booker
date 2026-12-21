using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Booker.Application.Payments;
using Booker.Infrastructure.Stripe;
using Microsoft.Extensions.Options;

namespace Booker.UnitTests;

/// <summary>Phase 10: webhook signature checks, amounts in Stripe's minor units and Stripe's refund states.</summary>
public sealed class StripeUnitTests
{
    private const string Platform = "whsec_unit_platform";
    private const string Connect = "whsec_unit_connect";
    private static readonly DateTimeOffset Now = new(2030, 6, 3, 12, 0, 0, TimeSpan.Zero);

    private static StripeWebhookVerifier Verifier(int tolerance = 300) =>
        new(Options.Create(new StripeKeys { PlatformWebhookSecret = Platform, ConnectWebhookSecret = Connect, WebhookToleranceSeconds = tolerance }), new FixedClock(Now));

    private static string Payload(string? account = null) =>
        "{\"id\":\"evt_1\",\"object\":\"event\",\"type\":\"checkout.session.completed\",\"created\":" + Now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)
        + ",\"api_version\":\"2025-09-30.clover\"" + (account is null ? string.Empty : ",\"account\":\"" + account + "\"")
        + ",\"data\":{\"object\":{\"id\":\"cs_1\",\"object\":\"checkout.session\",\"amount_total\":999999}}}";

    private static string Sign(string payload, string secret, DateTimeOffset at)
    {
        var t = at.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        return "t=" + t + ",v1=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(t + "." + payload)));
    }

    [Fact]
    public void A_genuine_event_is_read_for_its_identity_only()
    {
        var payload = Payload("acct_1");
        var verified = Verifier().Verify(payload, Sign(payload, Connect, Now), StripeEndpoint.Connect);
        Assert.Equal("evt_1", verified.Id);
        Assert.Equal("checkout.session.completed", verified.Type);
        Assert.Equal("acct_1", verified.AccountId);
        Assert.Equal("checkout.session", verified.ObjectType);
        Assert.Equal("cs_1", verified.ObjectId);
        Assert.Equal(Now.UtcDateTime, verified.CreatedUtc);
    }

    [Fact]
    public void Platform_events_ignore_any_account_and_need_the_platform_secret()
    {
        var payload = Payload();
        Assert.Null(Verifier().Verify(payload, Sign(payload, Platform, Now), StripeEndpoint.Platform).AccountId);
        Assert.Throws<StripeSignatureException>(() => Verifier().Verify(payload, Sign(payload, Connect, Now), StripeEndpoint.Platform));
    }

    [Fact]
    public void Tampered_stale_unsigned_or_accountless_connect_events_are_refused()
    {
        var payload = Payload("acct_1");
        var verifier = Verifier();
        Assert.Throws<StripeSignatureException>(() => verifier.Verify(payload.Replace("cs_1", "cs_2", StringComparison.Ordinal), Sign(payload, Connect, Now), StripeEndpoint.Connect));
        Assert.Throws<StripeSignatureException>(() => verifier.Verify(payload, Sign(payload, Connect, Now.AddMinutes(-6)), StripeEndpoint.Connect));
        Assert.Throws<StripeSignatureException>(() => verifier.Verify(payload, null, StripeEndpoint.Connect));
        Assert.Throws<StripeSignatureException>(() => verifier.Verify(payload, "t=1,v1=00", StripeEndpoint.Connect));
        var noAccount = Payload();
        Assert.Throws<StripeSignatureException>(() => verifier.Verify(noAccount, Sign(noAccount, Connect, Now), StripeEndpoint.Connect));
        Assert.Throws<StripeSignatureException>(() => verifier.Verify("not json", Sign("not json", Connect, Now), StripeEndpoint.Connect));
    }

    [Fact]
    public void Without_a_signing_secret_nothing_is_accepted()
    {
        var verifier = new StripeWebhookVerifier(Options.Create(new StripeKeys()), new FixedClock(Now));
        var payload = Payload();
        Assert.Throws<StripeSignatureException>(() => verifier.Verify(payload, Sign(payload, string.Empty, Now), StripeEndpoint.Platform));
    }

    [Theory]
    [InlineData(10.00, "GBP", 1000)]
    [InlineData(0.015, "EUR", 2)]
    [InlineData(5.99, "gbp", 599)]
    [InlineData(1200, "JPY", 1200)]
    public void Amounts_go_to_stripe_in_minor_units_and_back(decimal amount, string currency, long minor)
    {
        Assert.Equal(minor, StripeMoney.ToMinor(amount, currency));
        Assert.Equal(Math.Round(amount, currency == "JPY" ? 0 : 2, MidpointRounding.AwayFromZero), StripeMoney.FromMinor(minor, currency));
    }

    [Theory]
    [InlineData("succeeded", "Succeeded")]
    [InlineData("pending", "Pending")]
    [InlineData("failed", "Failed")]
    [InlineData("canceled", "Canceled")]
    [InlineData("requires_action", "RequiresAction")]
    [InlineData("something_new", "Pending")]
    public void Stripe_refund_states_map_to_ours(string stripe, string ours) => Assert.Equal(ours, RefundStatus.FromStripe(stripe));

    [Fact]
    public void Only_an_account_with_charges_and_active_card_payments_can_take_payments()
    {
        Assert.True(new ConnectedAccount("acct", true, false, true, "active", "gbp", "GB", null).CanAcceptPayments);
        Assert.False(new ConnectedAccount("acct", true, true, true, "pending", "gbp", "GB", null).CanAcceptPayments);
        Assert.False(new ConnectedAccount("acct", false, true, true, "active", "gbp", "GB", null).CanAcceptPayments);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
