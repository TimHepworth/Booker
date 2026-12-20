using System.Collections.Concurrent;
using Booker.Application.Abstractions;
using Microsoft.Extensions.Logging;

namespace Booker.Infrastructure.Email;

/// <summary>
/// Keeps sent emails in memory and logs that they were sent (never their content, which can hold
/// tokens). Used in Development and tests until a real provider is added (Phase 12). The
/// Development mailbox page reads from it.
/// </summary>
public sealed partial class DevelopmentEmailSender(DevelopmentMailbox mailbox, ILogger<DevelopmentEmailSender> logger) : IEmailSender
{
    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        mailbox.Add(message);
        LogQueued(logger, message.Category);
        return Task.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Development email of category {Category} stored in the development mailbox")]
    private static partial void LogQueued(ILogger logger, string category);
}

/// <summary>In-memory store of development emails (most recent first, capped).</summary>
public sealed class DevelopmentMailbox
{
    private const int Capacity = 200;
    private readonly ConcurrentQueue<StoredEmail> _messages = new();

    public void Add(EmailMessage message)
    {
        _messages.Enqueue(new StoredEmail(Guid.NewGuid(), DateTime.UtcNow, message));
        while (_messages.Count > Capacity && _messages.TryDequeue(out _))
        {
        }
    }

    public IReadOnlyList<StoredEmail> List() => _messages.Reverse().ToList();

    public IReadOnlyList<StoredEmail> ListFor(string to) =>
        List().Where(m => string.Equals(m.Message.To, to, StringComparison.OrdinalIgnoreCase)).ToList();
}

public sealed record StoredEmail(Guid Id, DateTime SentUtc, EmailMessage Message);
