using Booker.Application.Notifications;
using Booker.Application.Sms;

namespace Booker.Web.Models;

public sealed class SmsSettingsPageViewModel
{
    public required SmsSettings Settings { get; init; }

    public required IReadOnlyList<SmsTemplate> Templates { get; init; }

    /// <summary>Each template as a customer would get it, with its characters, encoding, segments and credits.</summary>
    public required IReadOnlyDictionary<(string Kind, string Culture), SmsPreview> Previews { get; init; }

    public required IReadOnlyList<SmsHistoryEntry> History { get; init; }

    public required IReadOnlyList<SmsCreditOffer> Offers { get; init; }

    public required SmsBalance Balance { get; init; }

    public SmsLowBalanceWarning? Warning { get; init; }

    public required string CurrencyCode { get; init; }

    /// <summary>Stripe is configured: a card can be saved for automatic top-up.</summary>
    public bool StripeEnabled { get; init; }

    /// <summary>"saved" or "cancelled" after the card setup Checkout.</summary>
    public string? CardResult { get; init; }

    public string ThresholdsText => string.Join(", ", Settings.Thresholds.Select(t => t.Threshold).OrderDescending());
}
