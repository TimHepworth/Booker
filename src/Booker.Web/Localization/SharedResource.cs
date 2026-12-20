namespace Booker.Web.Localization;

/// <summary>
/// Marker type for the shared RESX resources (Resources/SharedResource*.resx). Keys are stable,
/// dotted identifiers such as Nav.Dashboard. Keys starting with "Js." are sent to JavaScript.
/// </summary>
#pragma warning disable CA1052 // Marker type used only as a generic argument
public sealed class SharedResource
#pragma warning restore CA1052
{
}
