using System.Collections.Concurrent;
using System.Globalization;
using Booker.Application.Notifications;
using Booker.Domain.Messaging;

namespace Booker.Infrastructure.Sms;

/// <summary>A message the development provider "sent": kept in memory so it can be looked at, never sent anywhere.</summary>
public sealed record DevelopmentSmsMessage(string Id, string To, string? From, string Body, DateTime SentUtc);

/// <summary>
/// Used when Twilio is not configured (development, CI): accepts every message, keeps the last 200 in memory and
/// reports each as delivered with the segments the calculator gives. Nothing leaves the machine.
/// </summary>
public sealed class DevelopmentSmsProvider(TimeProvider clock) : ISmsProvider
{
    private readonly ConcurrentDictionary<string, DevelopmentSmsMessage> messages = new(StringComparer.Ordinal);
    private long sequence;

    public string ProviderCode => "Development";

    public IReadOnlyList<DevelopmentSmsMessage> Messages => [.. messages.Values.OrderByDescending(m => m.SentUtc)];

    public Task<SmsSubmitResult> SubmitAsync(SmsSubmitRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var id = "dev_" + Interlocked.Increment(ref sequence).ToString(CultureInfo.InvariantCulture);
        messages[id] = new DevelopmentSmsMessage(id, request.To, request.From, request.Body, clock.GetUtcNow().UtcDateTime);
        while (messages.Count > 200 && messages.Keys.MinBy(k => long.Parse(k[4..], CultureInfo.InvariantCulture)) is { } oldest)
        {
            messages.TryRemove(oldest, out _);
        }

        return Task.FromResult(new SmsSubmitResult(true, id, null));
    }

    public Task<SmsStatusResult> GetStatusAsync(string providerMessageId, CancellationToken cancellationToken = default)
    {
        int? segments = messages.TryGetValue(providerMessageId, out var message) ? SmsSegmentCalculator.Calculate(message.Body).Segments : 1;
        return Task.FromResult(new SmsStatusResult(providerMessageId, SmsStatuses.Delivered, "delivered", segments, null));
    }

    public bool TryParseStatusCallback(Uri url, IReadOnlyDictionary<string, string> form, string? signature, out SmsStatusResult status)
    {
        status = null!;
        return false;
    }
}
