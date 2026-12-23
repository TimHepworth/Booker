using System.Net;
using System.Net.Sockets;
using System.Text;
using Booker.Application.Abstractions;
using Booker.Infrastructure.Email;
using Booker.Web.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Booker.IntegrationTests;

/// <summary>
/// Phase 15, production configuration and deployment verification: the start-up check refuses an unsafe production
/// configuration and names the setting, the health endpoints answer for the host's probes, email goes out through a
/// real SMTP conversation, and pages carry the production security headers.
/// </summary>
public sealed class ProductionReadinessTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static IConfiguration Config(Dictionary<string, string?> values) => new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    private static Microsoft.Extensions.Hosting.Internal.HostingEnvironment Env(string name) => new() { EnvironmentName = name };

    private static Dictionary<string, string?> CompleteProduction() => new()
    {
        ["ConnectionStrings:Booker"] = "Server=db.example;Database=Booker;User ID=booker_app;Password=placeholder;Encrypt=true",
        ["AppUrls:PublicBaseUrl"] = "https://www.keybooker.com",
        ["Email:Smtp:Host"] = "smtp.example",
        ["Email:FromAddress"] = "no-reply@keybooker.com",
        ["DataProtection:CertificateThumbprint"] = "ABCDEF",
        ["DataProtection:KeyDirectory"] = "/var/keybooker/keys",
        ["Stripe:SecretKey"] = "sk_live_placeholder",
        ["Stripe:PlatformWebhookSecret"] = "whsec_a",
        ["Stripe:ConnectWebhookSecret"] = "whsec_b",
        ["Sms:Twilio:AccountSid"] = "AC123",
        ["AllowedHosts"] = "www.keybooker.com",
    };

    [Fact]
    public void A_complete_production_configuration_passes_and_development_is_never_checked()
    {
        var report = ProductionReadiness.Check(Config(CompleteProduction()), Env("Production"));
        Assert.Empty(report.Errors);
        Assert.Empty(report.Warnings);

        var development = ProductionReadiness.Check(Config([]), Env("Development"));
        Assert.Empty(development.Errors);
        Assert.Empty(development.Warnings);
    }

    [Fact]
    public void Each_missing_or_unsafe_production_setting_is_named()
    {
        var empty = ProductionReadiness.Check(Config([]), Env("Production"));
        Assert.Equal(4, empty.Errors.Count);
        Assert.Contains(empty.Errors, e => e.StartsWith("ConnectionStrings:Booker", StringComparison.Ordinal));
        Assert.Contains(empty.Errors, e => e.StartsWith("AppUrls:PublicBaseUrl", StringComparison.Ordinal));
        Assert.Contains(empty.Errors, e => e.StartsWith("Email:Smtp:Host", StringComparison.Ordinal));
        Assert.Contains(empty.Errors, e => e.StartsWith("DataProtection:", StringComparison.Ordinal));
        Assert.Contains(empty.Warnings, w => w.StartsWith("Stripe:SecretKey", StringComparison.Ordinal));
        Assert.Contains(empty.Warnings, w => w.StartsWith("Sms:Twilio", StringComparison.Ordinal));
        Assert.Contains(empty.Warnings, w => w.StartsWith("AllowedHosts", StringComparison.Ordinal));
        Assert.Contains(empty.Warnings, w => w.StartsWith("DataProtection:KeyDirectory", StringComparison.Ordinal));

        var unsafeValues = CompleteProduction();
        unsafeValues["ConnectionStrings:Booker"] = "Server=db;Database=Booker;User ID=sa;Password=placeholder;TrustServerCertificate=true";
        unsafeValues["AppUrls:PublicBaseUrl"] = "http://www.keybooker.com";
        unsafeValues["Stripe:ConnectWebhookSecret"] = null;
        var report = ProductionReadiness.Check(Config(unsafeValues), Env("Staging"));
        Assert.Equal(2, report.Errors.Count);
        Assert.Contains(report.Errors, e => e.StartsWith("AppUrls:PublicBaseUrl must be an https", StringComparison.Ordinal));
        Assert.Contains(report.Errors, e => e.StartsWith("Stripe:PlatformWebhookSecret and Stripe:ConnectWebhookSecret", StringComparison.Ordinal));
        Assert.Contains(report.Warnings, w => w.Contains("signs in as sa", StringComparison.Ordinal));
        Assert.Contains(report.Warnings, w => w.Contains("TrustServerCertificate", StringComparison.Ordinal));
        Assert.All(report.Errors.Concat(report.Warnings), m => Assert.DoesNotContain("placeholder", m, StringComparison.Ordinal));

        // Unprotected keys can be allowed deliberately (for example a single-instance trial), never by accident.
        var allowed = CompleteProduction();
        allowed.Remove("DataProtection:CertificateThumbprint");
        Assert.Single(ProductionReadiness.Check(Config(allowed), Env("Production")).Errors);
        allowed["DataProtection:AllowUnprotectedKeys"] = "true";
        Assert.Empty(ProductionReadiness.Check(Config(allowed), Env("Production")).Errors);
    }

    [Fact]
    public void The_application_refuses_to_start_in_production_with_an_incomplete_configuration()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Production");
            b.UseSetting("ConnectionStrings:Booker", sql.AppConnectionString);
            b.UseSetting("Email:Smtp:Host", string.Empty);
            b.UseSetting("Booker:Jobs:Enabled", "false");
        });
        var failure = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        var message = Flatten(failure);
        Assert.Contains("Booker cannot start", message, StringComparison.Ordinal);
        Assert.Contains("Email:Smtp:Host", message, StringComparison.Ordinal);
        Assert.Contains("DataProtection:", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Health_endpoints_report_live_and_ready_and_ready_fails_without_the_database()
    {
        using var client = sql.Web.CreateClient();
        using (var live = await client.GetAsync(new Uri("/health/live", UriKind.Relative), Ct))
        {
            Assert.Equal(HttpStatusCode.OK, live.StatusCode);
            Assert.Equal("Healthy", await live.Content.ReadAsStringAsync(Ct));
        }

        using (var ready = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), Ct))
        {
            Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
            Assert.Equal("Healthy", await ready.Content.ReadAsStringAsync(Ct));
        }

        // A database that cannot be reached: still alive, not ready, and the error is not shown.
        using var broken = new BookerWebFactory("Server=127.0.0.1,1;Database=Nothing;User ID=x;Password=y;Connect Timeout=2;TrustServerCertificate=true");
        using var brokenClient = broken.CreateClient();
        using (var live = await brokenClient.GetAsync(new Uri("/health/live", UriKind.Relative), Ct))
        {
            Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        }

        using var notReady = await brokenClient.GetAsync(new Uri("/health/ready", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, notReady.StatusCode);
        Assert.Equal("Unhealthy", await notReady.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Pages_carry_the_production_security_headers()
    {
        using var client = sql.Web.CreateClient();
        using var response = await client.GetAsync(new Uri("/", UriKind.Relative), Ct);
        Assert.Equal("same-origin", response.Headers.GetValues("Cross-Origin-Opener-Policy").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        var csp = response.Headers.GetValues("Content-Security-Policy").Single();
        Assert.Contains("frame-ancestors 'none'", csp, StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe-inline", csp, StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe-eval", csp, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Email_is_sent_through_a_real_smtp_conversation_with_text_and_html_parts()
    {
        using var server = await FakeSmtpServer.StartAsync();
        var options = Options.Create(new EmailOptions
        {
            FromAddress = "no-reply@keybooker.test",
            FromName = "KeyBooker",
            Smtp = new SmtpSettings { Host = "127.0.0.1", Port = server.Port, Security = "None", TimeoutSeconds = 10 },
        });
        var sender = new SmtpEmailSender(options, NullLogger<SmtpEmailSender>.Instance);
        await sender.SendAsync(new EmailMessage("customer@example.test", "Confirm your email", "<p>Hello <b>there</b></p>", "Hello there", "Account.Confirm"), Ct);

        var mail = await server.WaitForMessageAsync(Ct);
        Assert.Equal("<no-reply@keybooker.test>", mail.From);
        Assert.Equal(["<customer@example.test>"], mail.To);
        Assert.Contains("Subject: Confirm your email", mail.Data, StringComparison.Ordinal);
        Assert.Contains("X-KeyBooker-Category: Account.Confirm", mail.Data, StringComparison.Ordinal);
        Assert.Contains("text/plain", mail.Data, StringComparison.Ordinal);
        Assert.Contains("text/html", mail.Data, StringComparison.Ordinal);

        // A missing sender address is a configuration error, raised before anything is sent.
        var noFrom = new SmtpEmailSender(Options.Create(new EmailOptions { Smtp = options.Value.Smtp }), NullLogger<SmtpEmailSender>.Instance);
        await Assert.ThrowsAsync<InvalidOperationException>(() => noFrom.SendAsync(new EmailMessage("a@example.test", "s", "h", "t", "c"), Ct));
    }

    [Fact]
    public void Smtp_is_used_only_when_a_host_is_configured()
    {
        using (var development = new ServiceProviderScope(new Dictionary<string, string?>()))
        {
            Assert.IsType<DevelopmentEmailSender>(development.Provider.GetRequiredService<IEmailSender>());
        }

        using var smtp = new ServiceProviderScope(new Dictionary<string, string?> { ["Email:Smtp:Host"] = "smtp.example", ["Email:FromAddress"] = "a@example.test" });
        Assert.IsType<SmtpEmailSender>(smtp.Provider.GetRequiredService<IEmailSender>());
    }

    private static string Flatten(Exception exception)
    {
        var text = new StringBuilder();
        for (Exception? e = exception; e is not null; e = e.InnerException)
        {
            text.AppendLine(e.Message);
        }

        return text.ToString();
    }

    /// <summary>The infrastructure registrations alone, built from the given configuration.</summary>
    private sealed class ServiceProviderScope : IDisposable
    {
        public ServiceProviderScope(Dictionary<string, string?> values)
        {
            values.TryAdd("ConnectionStrings:Booker", "Server=unused;Database=unused");
            var services = new ServiceCollection().AddLogging();
            Booker.Infrastructure.DependencyInjection.AddBookerInfrastructure(services, Config(values));
            Provider = services.BuildServiceProvider();
        }

        public ServiceProvider Provider { get; }

        public void Dispose() => Provider.Dispose();
    }
}

/// <summary>A minimal SMTP server on a free local port that accepts one message (test only).</summary>
internal sealed class FakeSmtpServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly TaskCompletionSource<(string From, List<string> To, string Data)> _message = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private FakeSmtpServer(TcpListener listener) => _listener = listener;

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public static Task<FakeSmtpServer> StartAsync()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var server = new FakeSmtpServer(listener);
        _ = server.ServeAsync();
        return Task.FromResult(server);
    }

    public async Task<(string From, List<string> To, string Data)> WaitForMessageAsync(CancellationToken cancellationToken) =>
        await _message.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);

    private async Task ServeAsync()
    {
        try
        {
            using var client = await _listener.AcceptTcpClientAsync();
            using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII);
            await using var writer = new StreamWriter(stream, Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
            await writer.WriteLineAsync("220 fake.smtp ESMTP");
            string? from = null;
            var to = new List<string>();
            while (await reader.ReadLineAsync() is { } line)
            {
                var command = line.Split(' ', 2)[0].ToUpperInvariant();
                switch (command)
                {
                    case "EHLO" or "HELO":
                        await writer.WriteLineAsync("250-fake.smtp");
                        await writer.WriteLineAsync("250 8BITMIME");
                        break;
                    case "MAIL":
                        from = line[(line.IndexOf(':', StringComparison.Ordinal) + 1)..].Split(' ')[0];
                        await writer.WriteLineAsync("250 OK");
                        break;
                    case "RCPT":
                        to.Add(line[(line.IndexOf(':', StringComparison.Ordinal) + 1)..].Split(' ')[0]);
                        await writer.WriteLineAsync("250 OK");
                        break;
                    case "DATA":
                        await writer.WriteLineAsync("354 End data with <CR><LF>.<CR><LF>");
                        var data = new StringBuilder();
                        while (await reader.ReadLineAsync() is { } dataLine && dataLine != ".")
                        {
                            data.AppendLine(dataLine);
                        }

                        await writer.WriteLineAsync("250 OK queued");
                        _message.TrySetResult((from ?? string.Empty, to, data.ToString()));
                        break;
                    case "QUIT":
                        await writer.WriteLineAsync("221 Bye");
                        return;
                    default:
                        await writer.WriteLineAsync("250 OK");
                        break;
                }
            }
        }
        catch (Exception exception) when (exception is IOException or SocketException or ObjectDisposedException)
        {
            _message.TrySetException(exception);
        }
    }

    public void Dispose() => _listener.Stop();
}
