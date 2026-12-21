namespace Booker.Domain.Messaging;

/// <summary>
/// Turns a number as a business typed it ("07700 900123", "+33 6 12 34 56 78", "0033 6...") into E.164 for the SMS
/// provider. National numbers (a leading 0) take the business's country: United Kingdom (+44) or France (+33).
/// </summary>
public static class PhoneNumbers
{
    public static string? ToE164(string? raw, string countryCode)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var text = raw.Trim();
        var international = text.StartsWith('+');
        var digits = new string(text.Where(char.IsAsciiDigit).ToArray());
        if (text.Any(c => !(char.IsAsciiDigit(c) || c is ' ' or '-' or '.' or '(' or ')' or '+' or '/')) || text.LastIndexOf('+') > 0)
        {
            return null;
        }

        if (!international && digits.StartsWith("00", StringComparison.Ordinal))
        {
            digits = digits[2..];
            international = true;
        }
        else if (!international && digits.StartsWith('0'))
        {
            var prefix = countryCode.ToUpperInvariant() switch
            {
                "FR" => "33",
                _ => "44",
            };
            digits = prefix + digits[1..];
            international = true;
        }

        // "+44 (0)7700 900123": the national trunk zero after a country code is dropped.
        if (international && (digits.StartsWith("440", StringComparison.Ordinal) || digits.StartsWith("330", StringComparison.Ordinal)))
        {
            digits = digits[..2] + digits[3..];
        }

        return international && digits.Length is >= 8 and <= 15 && digits[0] != '0' ? "+" + digits : null;
    }

    /// <summary>The business's country for national numbers, from its default culture (fr-* is France, otherwise the UK).</summary>
    public static string CountryFromCulture(string? culture) =>
        culture is not null && culture.StartsWith("fr", StringComparison.OrdinalIgnoreCase) ? "FR" : "GB";
}
