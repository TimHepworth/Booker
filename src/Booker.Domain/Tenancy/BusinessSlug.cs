using System.Globalization;
using System.Text;

namespace Booker.Domain.Tenancy;

/// <summary>
/// Rules for the public booking slug used in /book/{slug}: lowercase ASCII letters, digits and
/// single hyphens, 3–80 characters.
/// </summary>
public static class BusinessSlug
{
    public const int MinLength = 3;
    public const int MaxLength = 80;

    private static readonly HashSet<string> Reserved = new(StringComparer.Ordinal)
    {
        "admin", "app", "api", "book", "login", "logout", "register", "pricing", "features", "industries",
        "contact", "privacy", "terms", "account", "www", "support", "help", "static", "assets"
    };

    /// <summary>Creates a slug candidate from a business name, e.g. "Café Élan" becomes "cafe-elan".</summary>
    public static string FromName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var normalised = name.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(normalised.Length);
        var lastWasHyphen = true;

        foreach (var c in normalised)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            var lower = char.ToLowerInvariant(c);
            if (lower is (>= 'a' and <= 'z') or (>= '0' and <= '9'))
            {
                builder.Append(lower);
                lastWasHyphen = false;
            }
            else if (!lastWasHyphen)
            {
                builder.Append('-');
                lastWasHyphen = true;
            }
        }

        var slug = builder.ToString().Trim('-');
        if (slug.Length > MaxLength)
        {
            slug = slug[..MaxLength].TrimEnd('-');
        }

        if (slug.Length < MinLength)
        {
            slug = (slug + "-business").Trim('-');
        }

        return Reserved.Contains(slug) ? slug + "-business" : slug;
    }

    public static bool IsValid(string? slug)
    {
        if (string.IsNullOrEmpty(slug) || slug.Length < MinLength || slug.Length > MaxLength)
        {
            return false;
        }

        if (slug[0] == '-' || slug[^1] == '-' || slug.Contains("--", StringComparison.Ordinal) || Reserved.Contains(slug))
        {
            return false;
        }

        return slug.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-');
    }

    /// <summary>Appends a numeric suffix, keeping within the maximum length.</summary>
    public static string WithSuffix(string slug, int suffix)
    {
        var tail = "-" + suffix.ToString(CultureInfo.InvariantCulture);
        var head = slug.Length + tail.Length > MaxLength ? slug[..(MaxLength - tail.Length)].TrimEnd('-') : slug;
        return head + tail;
    }
}
