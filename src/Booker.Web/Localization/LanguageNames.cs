using System.Globalization;

namespace Booker.Web.Localization;

/// <summary>Native language names for the language selector ("English", "Français").</summary>
public static class LanguageNames
{
    public static string NativeName(string culture)
    {
        var info = new CultureInfo(culture);
        var name = info.Parent.NativeName;
        return name.Length == 0 ? info.NativeName : char.ToUpper(name[0], info) + name[1..];
    }
}
