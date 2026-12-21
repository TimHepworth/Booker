using System.Globalization;
using System.Text;

namespace Booker.Application.Notifications;

/// <summary>
/// Fills a template's safe tokens (SMS.md §5). Only these are replaced: {BusinessName}, {Date}, {Time},
/// {StaffFirstName}, {CustomerFirstName} for SMS; {BusinessName}, {Credits}, {Amount}, {Link} for email. Nothing else
/// about the appointment (notes, service names) can reach a message.
/// </summary>
public static class SmsMessageFormatter
{
    public static readonly IReadOnlyList<string> SmsTokens = ["{BusinessName}", "{Date}", "{Time}", "{StaffFirstName}", "{CustomerFirstName}"];

    /// <summary>Replaces the tokens; an unknown token stays as written so the business sees it in the preview.</summary>
    public static string Render(string template, IReadOnlyDictionary<string, string?> values)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(values);
        var text = new StringBuilder(template);
        foreach (var (token, value) in values)
        {
            text.Replace(token, value ?? string.Empty);
        }

        return CollapseSpaces(text.ToString()).Trim();
    }

    /// <summary>The tokens of an appointment message, with the date and time in the appointment's time zone.</summary>
    public static Dictionary<string, string?> AppointmentValues(
        string businessName, DateTime startUtc, string? timeZoneId, string culture, string? staffName, string? customerGivenName, string? customerName)
    {
        var local = ToLocal(startUtc, timeZoneId);
        var format = CultureInfo.GetCultureInfo(culture);
        var french = culture.StartsWith("fr", StringComparison.OrdinalIgnoreCase);
        return new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["{BusinessName}"] = businessName,
            ["{Date}"] = local.ToString(french ? "dddd d MMMM" : "ddd d MMM", format),
            ["{Time}"] = local.ToString(french ? "H'h'mm" : "HH:mm", format),
            ["{StaffFirstName}"] = FirstWord(staffName),
            ["{CustomerFirstName}"] = string.IsNullOrWhiteSpace(customerGivenName) ? FirstWord(customerName) : customerGivenName.Trim(),
        };
    }

    public static DateTime ToLocal(DateTime utc, string? timeZoneId)
    {
        var value = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        if (string.IsNullOrEmpty(timeZoneId))
        {
            return value;
        }

        try
        {
            return TimeZoneInfo.ConvertTimeFromUtc(value, TimeZoneInfo.FindSystemTimeZoneById(timeZoneId));
        }
        catch (TimeZoneNotFoundException)
        {
            return value;
        }
    }

    private static string? FirstWord(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : name.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries)[0];

    private static string CollapseSpaces(string text)
    {
        var builder = new StringBuilder(text.Length);
        var previousSpace = false;
        foreach (var c in text)
        {
            var space = c == ' ';
            if (!(space && previousSpace))
            {
                builder.Append(c);
            }

            previousSpace = space;
        }

        return builder.ToString();
    }
}
