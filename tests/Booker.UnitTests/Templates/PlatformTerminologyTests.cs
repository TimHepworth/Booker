using Booker.Domain.Configuration;
using Booker.Web.Configuration;

namespace Booker.UnitTests.Templates;

public sealed class PlatformTerminologyTests
{
    public static TheoryData<string, string> TermsAndCultures()
    {
        var data = new TheoryData<string, string>();
        foreach (var key in ConfigurationConstants.AlwaysRequiredTerms.Concat(["Term.Resource", "Term.Session", "Term.Recipient"]))
        {
            data.Add(key, "en-GB");
            data.Add(key, "fr-FR");
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(TermsAndCultures))]
    public void Platform_has_a_default_for_every_generic_term(string key, string culture)
    {
        var forms = new ResourcePlatformTerminology().Find(key, culture);

        Assert.NotNull(forms);
        Assert.False(string.IsNullOrWhiteSpace(forms.Singular));
        Assert.False(string.IsNullOrWhiteSpace(forms.Plural));
    }

    [Fact]
    public void Platform_defaults_are_translated()
    {
        var platform = new ResourcePlatformTerminology();

        Assert.Equal("Customers", platform.Find("Term.Customer", "en-GB")!.Plural);
        Assert.Equal("Clients", platform.Find("Term.Customer", "fr-FR")!.Plural);
        Assert.Null(platform.Find("Term.Unknown", "en-GB"));
    }
}
