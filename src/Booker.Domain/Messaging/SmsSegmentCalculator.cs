using System.Globalization;

namespace Booker.Domain.Messaging;

public enum SmsEncoding
{
    Gsm7,
    Ucs2,
}

/// <summary>
/// How a message will be billed: its encoding, its length in that encoding's units (septets or UTF-16 code units),
/// its segments (one credit each) and the characters that forced UCS-2, if any.
/// </summary>
public sealed record SmsSegmentInfo(SmsEncoding Encoding, int Characters, int Units, int Segments, IReadOnlyList<string> NonGsmCharacters)
{
    /// <summary>One credit is one billable segment (spec §26).</summary>
    public int Credits => Segments;
}

/// <summary>
/// The SMS segment calculator (spec §26, SMS.md §4.1). Uses the official GSM 03.38 default alphabet and its extension
/// table: if every character is in them the message is GSM-7 (extension characters take two septets), otherwise
/// UCS-2 (characters outside the BMP, such as most emoji, take two units). A single message holds 160 septets or 70
/// units; concatenated parts hold 153 or 67, and an extension pair or a surrogate pair is never split across parts.
/// </summary>
public static class SmsSegmentCalculator
{
    public const int GsmSingle = 160;
    public const int GsmPart = 153;
    public const int Ucs2Single = 70;
    public const int Ucs2Part = 67;

    // GSM 03.38 basic character set (the escape code is not a character a message can contain).
    private const string Basic =
        "@£$¥èéùìòÇ\nØø\rÅåΔ_ΦΓΛΩΠΨΣΘΞÆæßÉ !\"#¤%&'()*+,-./0123456789:;<=>?¡ABCDEFGHIJKLMNOPQRSTUVWXYZÄÖÑÜ§¿abcdefghijklmnopqrstuvwxyzäöñüà";

    // GSM 03.38 extension table: each takes the escape septet plus its own.
    private const string Extension = "\f^{}\\[~]|€";

    private static readonly HashSet<char> BasicSet = [.. Basic];
    private static readonly HashSet<char> ExtensionSet = [.. Extension];

    public static SmsSegmentInfo Calculate(string? text)
    {
        text ??= string.Empty;
        var nonGsm = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var elements = StringInfo.GetTextElementEnumerator(text);
        var characters = 0;
        while (elements.MoveNext())
        {
            characters++;
            var element = (string)elements.Current;
            foreach (var ch in element)
            {
                if (!BasicSet.Contains(ch) && !ExtensionSet.Contains(ch))
                {
                    if (seen.Add(element))
                    {
                        nonGsm.Add(element);
                    }

                    break;
                }
            }
        }

        if (text.Length == 0)
        {
            return new SmsSegmentInfo(SmsEncoding.Gsm7, 0, 0, 0, []);
        }

        return nonGsm.Count == 0 ? Gsm(text, characters) : Ucs2(text, characters, nonGsm);
    }

    private static SmsSegmentInfo Gsm(string text, int characters)
    {
        var costs = text.Select(c => ExtensionSet.Contains(c) ? 2 : 1).ToList();
        var units = costs.Sum();
        return new SmsSegmentInfo(SmsEncoding.Gsm7, characters, units, units <= GsmSingle ? 1 : Pack(costs, GsmPart), []);
    }

    private static SmsSegmentInfo Ucs2(string text, int characters, IReadOnlyList<string> nonGsm)
    {
        // Indivisible units: a surrogate pair counts two and stays in one part.
        var costs = new List<int>();
        var runes = text.EnumerateRunes();
        foreach (var rune in runes)
        {
            costs.Add(rune.Utf16SequenceLength);
        }

        var units = costs.Sum();
        return new SmsSegmentInfo(SmsEncoding.Ucs2, characters, units, units <= Ucs2Single ? 1 : Pack(costs, Ucs2Part), nonGsm);
    }

    private static int Pack(IEnumerable<int> costs, int capacity)
    {
        var segments = 1;
        var used = 0;
        foreach (var cost in costs)
        {
            if (used + cost > capacity)
            {
                segments++;
                used = 0;
            }

            used += cost;
        }

        return segments;
    }

    /// <summary>True when the text can be sent in GSM-7.</summary>
    public static bool IsGsm(string text) => text.All(c => BasicSet.Contains(c) || ExtensionSet.Contains(c));
}
