using Booker.Application.Abstractions;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Booker.Infrastructure.Email;

/// <summary>Outgoing email settings (section <c>Email</c>). Credentials come from environment configuration only.</summary>
public sealed class EmailOptions
{
    public const string Section = "Email";

    /// <summary>The address emails come from, such as no-reply@keybooker.com.</summary>
    public string? FromAddress { get; set; }

    public string FromName { get; set; } = "KeyBooker";

    public SmtpSettings Smtp { get; set; } = new();

    /// <summary>True when an SMTP server is configured; otherwise the development mailbox is used.</summary>
    public bool UsesSmtp => !string.IsNullOrWhiteSpace(Smtp.Host);
}

public sealed class SmtpSettings
{
    public string? Host { get; set; }

    public int Port { get; set; } = 587;

    public string? UserName { get; set; }

    public string? Password { get; set; }

    /// <summary>Auto (STARTTLS when offered), StartTls (required), SslOnConnect (port 465) or None (local relays only).</summary>
    public string Security { get; set; } = "StartTls";

    public int TimeoutSeconds { get; set; } = 30;
}

/// <summary>
/// Sends email through an SMTP relay (Microsoft 365, SendGrid, Postmark, Amazon SES and others all offer one), so
/// the provider is a configuration choice. Logs the category only, never the recipient or content, which can hold
/// tokens (ARCHITECTURE §16).
/// </summary>
public sealed partial class SmtpEmailSender(IOptions<EmailOptions> options, ILogger<SmtpEmailSender> logger) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        var settings = options.Value;
        using var mime = BuildMessage(settings, message);
        using var client = new SmtpClient { Timeout = settings.Smtp.TimeoutSeconds * 1000 };
        await client.ConnectAsync(settings.Smtp.Host ?? throw new InvalidOperationException("Email:Smtp:Host is not configured."), settings.Smtp.Port, SecureSocket(settings.Smtp.Security), cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(settings.Smtp.UserName))
        {
            await client.AuthenticateAsync(settings.Smtp.UserName, settings.Smtp.Password ?? string.Empty, cancellationToken).ConfigureAwait(false);
        }

        await client.SendAsync(mime, cancellationToken).ConfigureAwait(false);
        await client.DisconnectAsync(true, cancellationToken).ConfigureAwait(false);
        LogSent(logger, message.Category);
    }

    internal static MimeMessage BuildMessage(EmailOptions settings, EmailMessage message)
    {
        if (string.IsNullOrWhiteSpace(settings.FromAddress))
        {
            throw new InvalidOperationException("Email:FromAddress is not configured.");
        }

        var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress(settings.FromName, settings.FromAddress));
        mime.To.Add(MailboxAddress.Parse(message.To));
        mime.Subject = message.Subject;
        mime.Headers.Add("X-KeyBooker-Category", message.Category);
        mime.Body = new BodyBuilder { HtmlBody = message.HtmlBody, TextBody = message.TextBody }.ToMessageBody();
        return mime;
    }

    internal static SecureSocketOptions SecureSocket(string security) => security switch
    {
        "None" => SecureSocketOptions.None,
        "Auto" => SecureSocketOptions.Auto,
        "SslOnConnect" => SecureSocketOptions.SslOnConnect,
        _ => SecureSocketOptions.StartTls,
    };

    [LoggerMessage(Level = LogLevel.Information, Message = "Email of category {Category} sent")]
    private static partial void LogSent(ILogger logger, string category);
}
