using Booker.Domain.Messaging;

namespace Booker.UnitTests;

/// <summary>Phase 12: the segment calculator (spec §26, SMS.md §4) with GSM-7, UCS-2, French text and concatenation.</summary>
public sealed class SmsSegmentCalculatorTests
{
    private static string Text(char c, int count) => new(c, count);

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(160, 1)]
    [InlineData(161, 2)]
    [InlineData(306, 2)]
    [InlineData(307, 3)]
    [InlineData(459, 3)]
    [InlineData(460, 4)]
    public void Gsm_messages_split_at_160_then_153(int length, int segments)
    {
        var info = SmsSegmentCalculator.Calculate(Text('a', length));
        Assert.Equal(SmsEncoding.Gsm7, info.Encoding);
        Assert.Equal(length, info.Units);
        Assert.Equal(segments, info.Segments);
        Assert.Equal(segments, info.Credits);
    }

    [Theory]
    [InlineData(70, 1)]
    [InlineData(71, 2)]
    [InlineData(134, 2)]
    [InlineData(135, 3)]
    public void Ucs2_messages_split_at_70_then_67(int length, int segments)
    {
        var info = SmsSegmentCalculator.Calculate("ê" + Text('a', length - 1));
        Assert.Equal(SmsEncoding.Ucs2, info.Encoding);
        Assert.Equal(length, info.Units);
        Assert.Equal(segments, info.Segments);
    }

    [Fact]
    public void Extension_characters_take_two_septets_and_are_never_split()
    {
        Assert.Equal(160, SmsSegmentCalculator.Calculate(Text('€', 80)).Units);
        Assert.Equal(1, SmsSegmentCalculator.Calculate(Text('€', 80)).Segments);
        Assert.Equal(2, SmsSegmentCalculator.Calculate(Text('a', 159) + "€").Segments); // 161 septets

        // 152 septets then an extension pair: the pair moves to the second part instead of being cut.
        var info = SmsSegmentCalculator.Calculate(Text('a', 152) + "{" + Text('a', 151) + "}");
        Assert.Equal(SmsEncoding.Gsm7, info.Encoding);
        Assert.Equal(152 + 2 + 151 + 2, info.Units); // 307 septets
        Assert.Equal(3, info.Segments); // 152 | 2+151 | 2
    }

    [Fact]
    public void French_text_uses_the_official_gsm_table()
    {
        // In GSM: à é è ù ì ò Ç É (and ü ä ö ñ). Not in GSM: â ê î ô û ë ï ÿ ç œ À È Ê Î Ô Û Œ.
        Assert.Equal(SmsEncoding.Ucs2, SmsSegmentCalculator.Calculate("Ça a été réservé à 14h, où êtes").Encoding);
        Assert.Equal(SmsEncoding.Gsm7, SmsSegmentCalculator.Calculate("Ça a été réservé à 14h, où et quand").Encoding);
        foreach (var c in new[] { "â", "ê", "î", "ô", "û", "ë", "ï", "ÿ", "ç", "œ", "À", "È", "Ê", "Î", "Ô", "Û", "Œ" })
        {
            var info = SmsSegmentCalculator.Calculate("Rendez-vous " + c);
            Assert.Equal(SmsEncoding.Ucs2, info.Encoding);
            Assert.Equal([c], info.NonGsmCharacters);
        }

        var mixed = SmsSegmentCalculator.Calculate("Votre rendez-vous chez Coiffure Élodie est confirmé pour demain à 9h. À bientôt !");
        Assert.Equal(SmsEncoding.Ucs2, mixed.Encoding);
        Assert.Equal(["À", "ô"], mixed.NonGsmCharacters); // É is in the GSM table
    }

    [Fact]
    public void Emoji_count_two_units_and_a_pair_is_never_split()
    {
        var single = SmsSegmentCalculator.Calculate("Hi 😀");
        Assert.Equal(SmsEncoding.Ucs2, single.Encoding);
        Assert.Equal(4, single.Characters);
        Assert.Equal(5, single.Units);

        // 66 units then an emoji: the pair does not fit the first 67-unit part.
        var split = SmsSegmentCalculator.Calculate(Text('a', 66) + "😀" + Text('a', 66));
        Assert.Equal(134, split.Units);
        Assert.Equal(3, split.Segments); // 66 | 2+65 | 1
    }

    [Fact]
    public void Line_breaks_and_gsm_symbols_stay_gsm()
    {
        var info = SmsSegmentCalculator.Calculate("Price: £20 @ 10:00\nRef #A1 (50%) ¿¡");
        Assert.Equal(SmsEncoding.Gsm7, info.Encoding);
        Assert.Empty(info.NonGsmCharacters);
        Assert.True(SmsSegmentCalculator.IsGsm("Hello [world]"));
        Assert.False(SmsSegmentCalculator.IsGsm("Hello ‘world’")); // typographic quotes are not GSM
    }
}
