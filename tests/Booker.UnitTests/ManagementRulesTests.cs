using Booker.Application.Management;
using Booker.Domain.Configuration;
using Booker.Domain.Management;
using Booker.Infrastructure.Data;
using Booker.Web.Models;

namespace Booker.UnitTests;

/// <summary>Phase 3 rules that need no database: capability-driven service validation, weekly hours and time zones.</summary>
public sealed class ManagementRulesTests
{
    private static readonly TimeOnly Nine = new(9, 0);
    private static readonly TimeOnly Five = new(17, 0);

    private static ServiceInput Service(int capacity = 1, PricingMode mode = PricingMode.Fixed, decimal? price = 20m, int cleanup = 0,
        params ServiceRequirement[] requirements) =>
        new(null, "Service", null, 30, mode, price, 0, cleanup, capacity, "blue", true, 0,
            requirements.Length == 0 ? [new ServiceRequirement(RequirementKind.Staff, null, 1)] : requirements);

    [Fact]
    public void A_plain_business_accepts_a_simple_fixed_price_service() =>
        Assert.Empty(ManagementFeatures.Default.Validate(Service()));

    [Fact]
    public void Optional_features_are_refused_until_the_template_enables_them()
    {
        var plain = ManagementFeatures.Default;

        Assert.Contains("Service.CapacityInvalid", plain.Validate(Service(capacity: 6)));
        Assert.Contains("Service.PricingModeNotAvailable", plain.Validate(Service(mode: PricingMode.PerHour)));
        Assert.Contains("Service.BuffersNotAvailable", plain.Validate(Service(cleanup: 10)));
        Assert.Contains("Service.ResourcesNotAvailable", plain.Validate(Service(requirements: new ServiceRequirement(RequirementKind.Resource, 4, 1))));
    }

    [Fact]
    public void Enabled_capabilities_allow_the_same_service_through_the_same_rules()
    {
        var rich = ManagementFeatures.Default with
        {
            UsesGroupCapacity = true,
            MaxCapacity = 12,
            UsesTimeBasedPricing = true,
            UsesBuffers = true,
            UsesResources = true,
        };

        Assert.Empty(rich.Validate(Service(capacity: 6)));
        Assert.Empty(rich.Validate(Service(mode: PricingMode.PerHour)));
        Assert.Empty(rich.Validate(Service(cleanup: 10)));
        Assert.Empty(rich.Validate(Service(requirements: new ServiceRequirement(RequirementKind.Resource, 4, 1))));
        Assert.Contains("Service.CapacityInvalid", rich.Validate(Service(capacity: 13)));
        Assert.Equal([PricingMode.Fixed, PricingMode.PerHour, PricingMode.Free], rich.PricingModes);
    }

    [Theory]
    [InlineData(PricingMode.Fixed, null, true)]
    [InlineData(PricingMode.Fixed, -1, true)]
    [InlineData(PricingMode.Fixed, 0, false)]
    [InlineData(PricingMode.Free, null, false)]
    public void Fixed_prices_must_be_entered_and_free_services_need_none(PricingMode mode, int? price, bool refused) =>
        Assert.Equal(refused, ManagementFeatures.Default.Validate(Service(mode: mode, price: price)).Contains("Service.PriceRequired"));

    [Fact]
    public void A_resource_requirement_must_name_its_type_and_a_staff_one_must_not() =>
        Assert.Contains("Service.RequirementInvalid", ManagementFeatures.Default.Validate(Service(requirements: new ServiceRequirement(RequirementKind.Staff, 3, 1))));

    [Fact]
    public void Weekly_hours_reject_overlaps_reversed_times_and_stray_breaks()
    {
        Assert.Empty(ManagementFeatures.ValidateWeek([new(1, Nine, Five), new(1, new(12, 0), new(13, 0), IntervalKind.Break)], allowBreaks: true));
        Assert.Contains("Hours.Overlap", ManagementFeatures.ValidateWeek([new(1, Nine, Five), new(1, new(16, 0), new(18, 0))], allowBreaks: false));
        Assert.Contains("Hours.IntervalInvalid", ManagementFeatures.ValidateWeek([new(2, Five, Nine)], allowBreaks: false));
        Assert.Contains("Hours.BreakOutsideHours", ManagementFeatures.ValidateWeek([new(1, Nine, Five), new(2, new(12, 0), new(13, 0), IntervalKind.Break)], allowBreaks: true));
        Assert.Contains("Hours.BreaksNotAllowed", ManagementFeatures.ValidateWeek([new(1, Nine, Five), new(1, new(12, 0), new(13, 0), IntervalKind.Break)], allowBreaks: false));
    }

    [Fact]
    public void The_week_editor_round_trips_working_hours_and_breaks()
    {
        IReadOnlyList<WeeklyInterval> stored = [new(1, Nine, Five), new(1, new(12, 0), new(13, 0), IntervalKind.Break), new(6, Nine, new(13, 0))];

        var week = WeekInput.From(stored);
        var (intervals, complete) = week.ToIntervals(allowBreaks: true);

        Assert.True(complete);
        Assert.Equal(7, week.Days.Count);
        Assert.False(week.Days[1].IsOpen);
        Assert.Equal(stored.OrderBy(i => i.DayOfWeek).ThenBy(i => i.Kind), intervals.OrderBy(i => i.DayOfWeek).ThenBy(i => i.Kind));
    }

    [Fact]
    public void An_open_day_without_times_is_reported_not_dropped()
    {
        var week = WeekInput.From([]);
        week.Days[2].IsOpen = true;
        week.Days[2].Start = Nine;

        Assert.False(week.ToIntervals(allowBreaks: false).Complete);
    }

    [Fact]
    public void Local_times_convert_to_utc_in_the_business_time_zone_including_clock_changes()
    {
        Assert.Equal(new DateTime(2027, 7, 1, 8, 0, 0, DateTimeKind.Utc), ManagementRules.ToUtc(new DateTime(2027, 7, 1, 9, 0, 0), "Europe/London"));
        Assert.Equal(new DateTime(2027, 1, 4, 8, 0, 0, DateTimeKind.Utc), ManagementRules.ToUtc(new DateTime(2027, 1, 4, 9, 0, 0), "Europe/Paris"));

        // 01:30 on 28 March 2027 does not exist in London; it moves forward to the first valid time.
        Assert.Equal(new DateTime(2027, 3, 28, 1, 0, 0, DateTimeKind.Utc), ManagementRules.ToUtc(new DateTime(2027, 3, 28, 1, 30, 0), "Europe/London"));
        Assert.True(ManagementRules.IsKnownTimeZone("Europe/London"));
        Assert.False(ManagementRules.IsKnownTimeZone("Mars/Olympus"));
    }

    [Fact]
    public void Time_off_without_times_covers_whole_days()
    {
        var form = new TimeOffForm { StartDate = new DateOnly(2027, 8, 2), EndDate = new DateOnly(2027, 8, 6) };

        Assert.Equal((new DateTime(2027, 8, 2), new DateTime(2027, 8, 7)), form.ToLocalRange());
        Assert.Null(new TimeOffForm { StartDate = new DateOnly(2027, 8, 6), EndDate = new DateOnly(2027, 8, 2) }.ToLocalRange());
    }

    [Fact]
    public void Weekly_interval_and_requirement_table_parameters_use_the_declared_types()
    {
        var parameters = new ParameterBuilder()
            .WeeklyIntervals("@Intervals", [new WeeklyInterval(1, Nine, Five)])
            .ServiceRequirements("@Requirements", [new ServiceRequirement(RequirementKind.Staff, null, 1), new ServiceRequirement(RequirementKind.Resource, 7, 2, 10, 30)])
            .WeeklyIntervals("@None", []);

        Assert.Equal("dbo.KB_TT_WeeklyInterval", parameters.Parameters[0].TypeName);
        Assert.Equal("dbo.KB_TT_ServiceRequirement", parameters.Parameters[1].TypeName);
        Assert.Null(parameters.Parameters[2].Value);
    }
}
