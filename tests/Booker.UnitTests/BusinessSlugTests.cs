using Booker.Domain.Tenancy;

namespace Booker.UnitTests;

public sealed class BusinessSlugTests
{
    [Theory]
    [InlineData("Café Élan", "cafe-elan")]
    [InlineData("  The Barber's  Chair!! ", "the-barber-s-chair")]
    [InlineData("Salon d'Été", "salon-d-ete")]
    [InlineData("A", "a-business")]
    [InlineData("Admin", "admin-business")]
    [InlineData("Studio 54", "studio-54")]
    public void FromName_produces_valid_lowercase_ascii_slugs(string name, string expected)
    {
        var slug = BusinessSlug.FromName(name);

        Assert.Equal(expected, slug);
        Assert.True(BusinessSlug.IsValid(slug));
    }

    [Fact]
    public void FromName_truncates_long_names_to_the_maximum_length()
    {
        var slug = BusinessSlug.FromName(new string('a', 200));

        Assert.Equal(BusinessSlug.MaxLength, slug.Length);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ab")]
    [InlineData("-abc")]
    [InlineData("abc-")]
    [InlineData("ab--c")]
    [InlineData("ABC")]
    [InlineData("caf\u00e9")]
    [InlineData("login")]
    public void IsValid_rejects_bad_or_reserved_slugs(string? slug) => Assert.False(BusinessSlug.IsValid(slug));

    [Fact]
    public void WithSuffix_keeps_within_maximum_length()
    {
        var slug = BusinessSlug.WithSuffix(new string('a', 80), 12);

        Assert.True(slug.Length <= BusinessSlug.MaxLength);
        Assert.EndsWith("-12", slug, StringComparison.Ordinal);
        Assert.True(BusinessSlug.IsValid(slug));
    }
}
