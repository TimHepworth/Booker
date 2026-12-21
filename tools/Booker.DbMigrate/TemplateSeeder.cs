using Booker.Application;
using Booker.Application.Templates;
using Booker.Application.Tenancy;
using Booker.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Booker.DbMigrate;

/// <summary>
/// Imports and publishes the platform templates in /database/seed/templates after the scripts have run
/// (TEMPLATE_SCHEMA §6). Uses the application's own validator and procedures, so a template that the
/// application would refuse never reaches the database. Safe to run every time: an unchanged published
/// version is skipped, and a published version whose file has changed stops the update.
/// </summary>
public sealed class TemplateSeeder(string databaseFolder, TextWriter log)
{
    public string TemplatesFolder => Path.Combine(databaseFolder, "seed", "templates");

    public IReadOnlyList<string> TemplateFiles() =>
        Directory.Exists(TemplatesFolder)
            ? [.. Directory.EnumerateFiles(TemplatesFolder, "*.json").Order(StringComparer.Ordinal)]
            : [];

    public async Task<IReadOnlyList<TemplateImportResult>> SeedAsync(string connectionString, IReadOnlyList<string>? cultures = null, CancellationToken cancellationToken = default)
    {
        await using var provider = BuildServices(connectionString, cultures);
        var results = new List<TemplateImportResult>();
        foreach (var file in TemplateFiles())
        {
            await using var scope = provider.CreateAsyncScope();
            var importer = scope.ServiceProvider.GetRequiredService<TemplateImporter>();
            var name = Path.GetFileName(file);
            try
            {
                var json = await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false);
                var result = await importer.ImportAsync(json, publish: true, cancellationToken: cancellationToken).ConfigureAwait(false);
                results.Add(result);
                await log.WriteLineAsync(result.Outcome == TemplateImportOutcome.Imported
                    ? $"template {name}: published"
                    : $"template {name}: unchanged").ConfigureAwait(false);
            }
            catch (TemplateValidationException ex)
            {
                throw new MigrationException($"Template {name} is invalid:{Environment.NewLine}  " + string.Join(Environment.NewLine + "  ", ex.Errors), ex);
            }
            catch (Domain.Exceptions.ImmutableRecordException ex)
            {
                throw new MigrationException($"Template {name} has changed, but that version is already published. Published versions never change: copy it to a new version number.", ex);
            }
        }

        return results;
    }

    /// <summary>The application's own services over the given database, for the tool's data steps.</summary>
    internal static ServiceProvider BuildServices(string connectionString, IReadOnlyList<string>? cultures = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Booker"] = connectionString })
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(typeof(ILogger<>), typeof(Logger<>));
        services.AddMemoryCache();
        services.Configure<TenancyOptions>(o =>
        {
            foreach (var culture in cultures ?? TenancyOptions.DefaultSupportedCultures)
            {
                o.SupportedCultures.Add(culture);
            }
        });
        services.AddBookerApplication();
        services.AddBookerInfrastructure(configuration);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }
}
