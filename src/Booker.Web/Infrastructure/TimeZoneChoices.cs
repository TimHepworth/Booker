namespace Booker.Web.Infrastructure;

/// <summary>
/// IANA time zones offered at registration. Stored as IANA ids (ARCHITECTURE §7.8). The list can be
/// extended without schema changes.
/// </summary>
public static class TimeZoneChoices
{
    public const string Default = "Europe/London";

    public static IReadOnlyList<string> All { get; } =
    [
        "Europe/London", "Europe/Dublin", "Europe/Paris", "Europe/Brussels", "Europe/Luxembourg", "Europe/Monaco",
        "Europe/Zurich", "Europe/Amsterdam", "Europe/Berlin", "Europe/Madrid", "Europe/Lisbon", "Europe/Rome",
        "Atlantic/Canary", "Indian/Reunion", "America/Martinique", "America/Guadeloupe", "America/Cayenne",
        "America/Toronto", "Pacific/Noumea", "Pacific/Tahiti", "Africa/Casablanca", "Africa/Dakar", "Africa/Abidjan",
    ];
}
