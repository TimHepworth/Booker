using Booker.Application.Booking;
using Booker.Application.Tenancy;

namespace Booker.Application.Entitlements;

/// <summary>
/// Counts appointments against the monthly limit inside the booking's own transaction (ARCHITECTURE §9.3, PRICING
/// §4): every new appointment record counts once in the month it is created, whatever its date and source; a
/// temporary payment reservation counts only when it is confirmed. Edits, moves, attendees joining a session and
/// status changes never count, and cancelling gives nothing back. The booking engine knows only
/// <see cref="IBookingCommandGuard"/>.
/// </summary>
public sealed class MonthlyAppointmentQuotaGuard(ISubscriptionRepository subscriptions, ITenantRepository tenants, TimeProvider clock) : IBookingCommandGuard
{
    public const string Reserved = "Reserved";
    public const string Cancelled = "Cancelled";

    public async Task BeforePersistAsync(BookingCommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!Counts(context))
        {
            return;
        }

        var period = await SubscriptionEntitlementService.PeriodStartAsync(tenants, clock, context.TenantId, cancellationToken).ConfigureAwait(false);
        await subscriptions.ConsumeAsync(context.TenantId, FeatureKeys.MonthlyAppointments, period, 1, cancellationToken).ConfigureAwait(false);
    }

    public Task AfterPersistAsync(BookingCommandContext context, CancellationToken cancellationToken = default) => Task.CompletedTask;

    /// <summary>Whether the operation creates a counted appointment.</summary>
    public static bool Counts(BookingCommandContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Operation switch
        {
            BookingOperation.Create => context.StatusCode != Reserved,
            BookingOperation.ChangeStatus => context.FromStatusCode == Reserved && context.StatusCode is not (Reserved or Cancelled),
            _ => false,
        };
    }
}
