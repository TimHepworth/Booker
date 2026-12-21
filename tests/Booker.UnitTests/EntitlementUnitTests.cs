using System.Text.Json.Nodes;
using Booker.Application.Booking;
using Booker.Application.Configuration;
using Booker.Application.Entitlements;

namespace Booker.UnitTests;

/// <summary>
/// Phase 9 rules that need no database: which capabilities a business's features leave on, which booking operations
/// use up the monthly appointment allowance, and where a business's month starts.
/// </summary>
public sealed class EntitlementUnitTests
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> Requirements = new Dictionary<string, IReadOnlyList<string>>
    {
        ["Recurrence"] = ["RecurringAppointments"],
        ["ResourceAllocation"] = [FeatureKeys.ResourceScheduling],
        ["Waitlist"] = ["Waitlists", "RecurringAppointments"],
    };

    private static EntitlementSet Set(params (string Key, bool Enabled)[] features) =>
        new(1, "Test", false, SubscriptionStatus.Active, null, false, null,
            features.ToDictionary(f => f.Key, f => new EntitlementValue(f.Key, false, f.Enabled, null, false)));

    private static ResolvedCapability Capability(string code, string? mode = null) =>
        new(code, mode is null ? new Dictionary<string, JsonNode?>() : new Dictionary<string, JsonNode?> { ["mode"] = JsonValue.Create(mode) });

    private static Dictionary<string, ResolvedCapability> Capabilities(params ResolvedCapability[] capabilities) =>
        capabilities.ToDictionary(c => c.Code);

    [Fact]
    public void A_capability_stays_on_only_when_every_feature_it_needs_is_included()
    {
        var capabilities = Capabilities(Capability("Recurrence"), Capability("Waitlist"), Capability("Deposits"));

        var none = EntitlementCapabilityFilter.Filter(Set(), Requirements, capabilities);
        Assert.Equal(["Deposits"], none.Keys);

        var some = EntitlementCapabilityFilter.Filter(Set(("RecurringAppointments", true), ("Waitlists", false)), Requirements, capabilities);
        Assert.Equal(["Deposits", "Recurrence"], some.Keys.Order());

        var all = EntitlementCapabilityFilter.Filter(Set(("RecurringAppointments", true), ("Waitlists", true)), Requirements, capabilities);
        Assert.Equal(3, all.Count);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("Optional", true)]
    [InlineData("Required", false)]
    public void Without_resource_scheduling_a_resource_can_still_be_the_diary_column_when_staff_are_not_required(string? staffMode, bool kept)
    {
        var capabilities = staffMode is null
            ? Capabilities(Capability("ResourceAllocation"))
            : Capabilities(Capability("ResourceAllocation"), Capability("StaffAllocation", staffMode));

        var filtered = EntitlementCapabilityFilter.Filter(Set(), Requirements, capabilities);

        Assert.Equal(kept, filtered.ContainsKey("ResourceAllocation"));
        Assert.True(EntitlementCapabilityFilter.Filter(Set((FeatureKeys.ResourceScheduling, true)), Requirements, capabilities).ContainsKey("ResourceAllocation"));
    }

    [Fact]
    public void Unknown_features_are_off_and_unknown_limits_are_zero()
    {
        var set = new EntitlementSet(1, "Test", false, null, null, false, null, new Dictionary<string, EntitlementValue>
        {
            [FeatureKeys.MaximumStaff] = new(FeatureKeys.MaximumStaff, true, false, 3, false),
            [FeatureKeys.MonthlyAppointments] = new(FeatureKeys.MonthlyAppointments, true, false, null, false),
        });

        Assert.False(set.IsEnabled("NoSuchFeature"));
        Assert.False(set.IsEnabled(FeatureKeys.MaximumStaff));
        Assert.Equal(3, set.Limit(FeatureKeys.MaximumStaff));
        Assert.Null(set.Limit(FeatureKeys.MonthlyAppointments));
        Assert.Equal(0, set.Limit("NoSuchLimit"));
        Assert.True(new LimitCheck(FeatureKeys.MaximumStaff, 3, 2, 1).Allowed);
        Assert.False(new LimitCheck(FeatureKeys.MaximumStaff, 3, 3, 1).Allowed);
        Assert.True(new LimitCheck(FeatureKeys.MaximumStaff, null, 300, 1).Allowed);
        Assert.True(new UsageItem(FeatureKeys.MaximumStaff, 4, 3).IsOver);
        Assert.False(new UsageItem(FeatureKeys.MaximumStaff, 3, 3).IsOver);
    }

    [Theory]
    [InlineData(BookingOperation.Create, "Confirmed", null, true)]
    [InlineData(BookingOperation.Create, "Reserved", null, false)]
    [InlineData(BookingOperation.ChangeStatus, "Confirmed", "Reserved", true)]
    [InlineData(BookingOperation.ChangeStatus, "Cancelled", "Reserved", false)]
    [InlineData(BookingOperation.ChangeStatus, "Cancelled", "Confirmed", false)]
    [InlineData(BookingOperation.ChangeStatus, "Completed", "Confirmed", false)]
    [InlineData(BookingOperation.Update, "Confirmed", null, false)]
    [InlineData(BookingOperation.AddAttendee, "Confirmed", null, false)]
    [InlineData(BookingOperation.RemoveAttendee, "Confirmed", null, false)]
    public void Only_a_new_appointment_or_a_confirmed_reservation_uses_the_monthly_allowance(BookingOperation operation, string status, string? from, bool counts)
    {
        var context = new BookingCommandContext(1, operation, BookingSource.Staff, DateTime.UtcNow, status) { FromStatusCode = from };
        Assert.Equal(counts, MonthlyAppointmentQuotaGuard.Counts(context));
    }

    [Theory]
    [InlineData("2027-01-31T23:30:00", "Europe/London", "2027-01-01")]
    [InlineData("2027-01-31T23:30:00", "Europe/Paris", "2027-02-01")]
    [InlineData("2027-06-30T23:30:00", "Europe/London", "2027-07-01")]
    [InlineData("2027-03-01T00:30:00", "America/New_York", "2027-02-01")]
    public void The_month_starts_at_midnight_where_the_business_is(string utc, string timeZone, string expected)
    {
        Assert.Equal(DateOnly.Parse(expected, System.Globalization.CultureInfo.InvariantCulture),
            SubscriptionEntitlementService.PeriodStart(DateTime.Parse(utc, System.Globalization.CultureInfo.InvariantCulture), timeZone));
    }
}
