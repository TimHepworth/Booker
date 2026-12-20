namespace Booker.Application.Abstractions;

/// <summary>Email channel abstraction. Providers are implemented in Infrastructure.</summary>
public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default);
}

public sealed record EmailMessage(string To, string Subject, string HtmlBody, string TextBody, string Category);
