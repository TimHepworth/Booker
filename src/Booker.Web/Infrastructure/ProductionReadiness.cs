using Booker.Infrastructure.Data;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection;

namespace Booker.Web.Infrastructure;

/// <summary>What the start-up check found: errors stop the application outside Development; warnings are logged.</summary>
public sealed record ReadinessReport(IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings);

/// <summary>
/// Production configuration checks (Phase 15, DEPLOYMENT.md §4). Outside Development the application refuses to start
/// when a setting it cannot run safely without is missing, rather than failing later in front of a customer. Messages
/// name settings, never their values.
/// </summary>
public static partial class ProductionReadiness
{
    /// <summary>Logs the warnings and, when there are errors, logs them and stops the application.</summary>
    public static void Enforce(IConfiguration configuration, IHostEnvironment environment, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        var report = Check(configuration, environment);
        foreach (var warning in report.Warnings)
        {
            LogWarning(logger, warning);
        }

        foreach (var error in report.Errors)
        {
            LogError(logger, error);
        }

        if (report.Errors.Count > 0)
        {
            throw new InvalidOperationException("Booker cannot start: " + string.Join(" ", report.Errors));
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Configuration: {Warning}")]
    private static partial void LogWarning(ILogger logger, string warning);

    [LoggerMessage(Level = LogLevel.Critical, Message = "Configuration: {Error}")]
    private static partial void LogError(ILogger logger, string error);

    public static ReadinessReport Check(IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);
        var errors = new List<string>();
        var warnings = new List<string>();
        if (environment.IsDevelopment())
        {
            return new ReadinessReport(errors, warnings);
        }

        var connectionString = configuration.GetConnectionString("Booker");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            errors.Add("ConnectionStrings:Booker is not set.");
        }
        else
        {
            var review = ConnectionStringReview.Of(connectionString);
            if (review.UsesSaLogin)
            {
                warnings.Add("ConnectionStrings:Booker signs in as sa. Use a login that is only a member of kb_app_executor (DEPLOYMENT.md §3).");
            }

            if (review.TrustsAnyServerCertificate)
            {
                warnings.Add("ConnectionStrings:Booker trusts any server certificate (TrustServerCertificate=true).");
            }
        }

        if (!Uri.TryCreate(configuration["AppUrls:PublicBaseUrl"], UriKind.Absolute, out var publicUrl) || publicUrl.Scheme != Uri.UriSchemeHttps)
        {
            errors.Add("AppUrls:PublicBaseUrl must be an https address.");
        }

        if (string.IsNullOrWhiteSpace(configuration["Email:Smtp:Host"]) || string.IsNullOrWhiteSpace(configuration["Email:FromAddress"]))
        {
            errors.Add("Email:Smtp:Host and Email:FromAddress must be set: sign-in needs a confirmed email address.");
        }

        if (!HasKeyProtection(configuration) && !configuration.GetValue("DataProtection:AllowUnprotectedKeys", false))
        {
            errors.Add("DataProtection:CertificatePath or DataProtection:CertificateThumbprint must be set to encrypt the key ring at rest.");
        }

        if (string.IsNullOrWhiteSpace(configuration["DataProtection:KeyDirectory"]))
        {
            warnings.Add("DataProtection:KeyDirectory is not set: keys stay in this machine's user profile, so a new container or a second instance signs everyone out.");
        }

        if (string.IsNullOrWhiteSpace(configuration["Stripe:SecretKey"]))
        {
            warnings.Add("Stripe:SecretKey is not set: subscriptions, deposits and SMS purchases are off.");
        }
        else if (string.IsNullOrWhiteSpace(configuration["Stripe:PlatformWebhookSecret"]) || string.IsNullOrWhiteSpace(configuration["Stripe:ConnectWebhookSecret"]))
        {
            errors.Add("Stripe:PlatformWebhookSecret and Stripe:ConnectWebhookSecret must be set when Stripe is on.");
        }

        if (string.IsNullOrWhiteSpace(configuration["Sms:Twilio:AccountSid"]))
        {
            warnings.Add("Sms:Twilio is not set: SMS messages are not sent.");
        }

        if ((configuration["AllowedHosts"] ?? "*") == "*")
        {
            warnings.Add("AllowedHosts is '*'; list the site's host names.");
        }

        return new ReadinessReport(errors, warnings);
    }

    private static bool HasKeyProtection(IConfiguration configuration) =>
        !string.IsNullOrWhiteSpace(configuration["DataProtection:CertificatePath"]) || !string.IsNullOrWhiteSpace(configuration["DataProtection:CertificateThumbprint"]);

    /// <summary>
    /// Keeps the data protection key ring in the shared folder named by DataProtection:KeyDirectory (so every instance
    /// and every new container reads the same keys) and encrypts it at rest with a certificate (ADR-009), when configured.
    /// </summary>
    public static IDataProtectionBuilder ProtectKeysFromConfiguration(this IDataProtectionBuilder builder, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configuration);
        var directory = configuration["DataProtection:KeyDirectory"];
        if (!string.IsNullOrWhiteSpace(directory))
        {
            builder.PersistKeysToFileSystem(new DirectoryInfo(directory));
        }

        var path = configuration["DataProtection:CertificatePath"];
        var thumbprint = configuration["DataProtection:CertificateThumbprint"];
        X509Certificate2? certificate = null;
        if (!string.IsNullOrWhiteSpace(path))
        {
            certificate = X509CertificateLoader.LoadPkcs12FromFile(path, configuration["DataProtection:CertificatePassword"]);
        }
        else if (!string.IsNullOrWhiteSpace(thumbprint))
        {
            certificate = FindInStore(thumbprint, StoreLocation.CurrentUser) ?? FindInStore(thumbprint, StoreLocation.LocalMachine)
                ?? throw new InvalidOperationException("The DataProtection:CertificateThumbprint certificate was not found.");
        }

        return certificate is null ? builder : builder.ProtectKeysWithCertificate(certificate);
    }

    private static X509Certificate2? FindInStore(string thumbprint, StoreLocation location)
    {
        using var store = new X509Store(StoreName.My, location);
        store.Open(OpenFlags.ReadOnly);
        var found = store.Certificates.Find(X509FindType.FindByThumbprint, thumbprint, validOnly: false);
        return found.Count > 0 ? found[0] : null;
    }
}
