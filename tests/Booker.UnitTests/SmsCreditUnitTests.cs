using System.Globalization;
using Booker.Application.Sms;
using Booker.Domain.Exceptions;
using Booker.Infrastructure.Data;
using Booker.Web.Infrastructure;

namespace Booker.UnitTests;

/// <summary>Phase 11: quantity discounts worked out from the stored prices, SMS error mapping and per-credit prices.</summary>
public sealed class SmsCreditUnitTests
{
    private static SmsCreditPackage Package(string code, int credits, decimal amount, bool recommended = false) =>
        new(code, credits, amount, "GBP", recommended, true);

    [Fact]
    public void The_specified_packages_show_their_price_per_credit_and_saving()
    {
        // Spec §25 launch prices: the discounts come from these figures, not from the code.
        var offers = SmsCreditService.Offers(
        [
            Package("Sms50", 50, 3.00m), Package("Sms100", 100, 5.50m), Package("Sms250", 250, 12.50m, true),
            Package("Sms500", 500, 22.50m), Package("Sms1000", 1000, 40.00m), Package("Sms2500", 2500, 87.50m),
        ]);

        Assert.Equal([0.06m, 0.055m, 0.05m, 0.045m, 0.04m, 0.035m], offers.Select(o => o.PricePerCredit));
        Assert.Equal([0, 8, 16, 25, 33, 41], offers.Select(o => o.SavingPercent));
        Assert.True(offers.Single(o => o.Code == "Sms250").IsRecommended);
    }

    [Fact]
    public void Savings_are_measured_against_the_dearest_credit_and_never_negative()
    {
        var offers = SmsCreditService.Offers([Package("Big", 1000, 30m), Package("Odd", 10, 0.50m), Package("Free", 10, 0m)]);
        Assert.Equal(2, offers.Count); // a package without a price is not offered
        Assert.Equal([40, 0], offers.Select(o => o.SavingPercent));
        Assert.Empty(SmsCreditService.Offers([]));
    }

    [Fact]
    public void Sms_wallet_errors_map_to_their_own_exceptions()
    {
        var procedure = new StoredProcedure("dbo.KB_SP_SmsWallet_Reserve");
        var original = new InvalidOperationException("original");
        Assert.Equal("Sms.InsufficientCredits", Assert.IsType<InsufficientSmsCreditException>(SqlErrorTranslator.Translate(53001, "x", original, procedure)).ReasonCode);
        Assert.Equal("Sms.IdempotencyConflict", Assert.IsType<IdempotencyConflictException>(SqlErrorTranslator.Translate(53002, "x", original, procedure)).ReasonCode);
    }

    [Fact]
    public void Per_credit_prices_keep_enough_decimals_to_tell_packages_apart()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-GB");
            Assert.Equal("£0.035", Money.Format(0.035m, "GBP", 3));
            Assert.Equal("£12.50", Money.Format(12.50m, "GBP"));
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            Assert.Equal("0,035 €", Money.Format(0.035m, "EUR", 3).Replace('\u202f', ' ').Replace('\u00a0', ' '));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
