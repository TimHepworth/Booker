namespace Booker.Domain.Booking;

/// <summary>A platform appointment status and the behaviour flags the engine reads instead of its name (ARCHITECTURE §7.5).</summary>
public sealed record AppointmentStatusBehaviour(
    string Code, bool BlocksCapacity, bool IsTerminal, bool IsCancellation, bool CountsAsAttended, int SortOrder);

/// <summary>The statuses and allowed transitions (platform data from KB_AppointmentStatuses).</summary>
public sealed class AppointmentStatusCatalogue(
    IReadOnlyList<AppointmentStatusBehaviour> statuses, IReadOnlyCollection<(string From, string To)> transitions)
{
    /// <summary>The status of a temporary reservation held while a customer pays (ARCHITECTURE §7.10).</summary>
    public const string Reserved = "Reserved";

    public const string Cancelled = "Cancelled";

    private readonly Dictionary<string, AppointmentStatusBehaviour> byCode = statuses.ToDictionary(s => s.Code, StringComparer.Ordinal);
    private readonly HashSet<(string, string)> allowed = [.. transitions];

    public IReadOnlyList<AppointmentStatusBehaviour> Statuses { get; } = statuses;

    public AppointmentStatusBehaviour? Find(string code) => byCode.GetValueOrDefault(code);

    public bool CanTransition(string from, string to) => allowed.Contains((from, to));

    public IEnumerable<string> NextStatuses(string from) => allowed.Where(t => t.Item1 == from).Select(t => t.Item2);
}
