using System.Globalization;
using Booker.Domain.Configuration;

namespace Booker.Web.Infrastructure;

/// <summary>Formats amounts in the business's currency with the reader's number conventions.</summary>
public static class Money
{
    public static string Format(decimal amount, string currencyCode) => Format(amount, currencyCode, null);

    /// <summary>An amount with a set number of decimals, such as a price per SMS credit (£0.035).</summary>
    public static string Format(decimal amount, string currencyCode, int? decimals)
    {
        var format = (NumberFormatInfo)CultureInfo.CurrentCulture.NumberFormat.Clone();
        format.CurrencySymbol = currencyCode switch
        {
            "GBP" => "£",
            "EUR" => "€",
            _ => currencyCode + " ",
        };
        if (decimals is { } places)
        {
            format.CurrencyDecimalDigits = places;
        }

        return amount.ToString("C", format);
    }

    /// <summary>The price label for a service: free, a fixed price, or a price per hour.</summary>
    public static string ServicePrice(PricingMode mode, decimal? amount, string currencyCode, string freeText, string perHourFormat) => mode switch
    {
        PricingMode.Free => freeText,
        PricingMode.PerHour when amount is { } a => string.Format(CultureInfo.CurrentCulture, perHourFormat, Format(a, currencyCode)),
        _ when amount is { } a => Format(a, currencyCode),
        _ => string.Empty,
    };
}
