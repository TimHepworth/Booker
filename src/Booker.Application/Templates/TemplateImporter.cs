using System.Security.Cryptography;
using System.Text;
using Booker.Domain.Configuration;
using Booker.Domain.Exceptions;
using Microsoft.Extensions.Logging;

namespace Booker.Application.Templates;

public enum TemplateImportOutcome
{
    /// <summary>The version was stored (and published when asked).</summary>
    Imported,

    /// <summary>The same version with identical content is already published; nothing changed.</summary>
    Unchanged,
}

public sealed record TemplateImportResult(string TemplateCode, int VersionNumber, int TemplateVersionId, TemplateImportOutcome Outcome);

/// <summary>
/// Validates a template file and stores it (TEMPLATE_SCHEMA §6). A published version is immutable: importing it
/// again with the same content does nothing, and with different content fails, so a change needs a new version number.
/// </summary>
public sealed partial class TemplateImporter(
    TemplateValidator validator,
    ITemplateRepository templates,
    IReferenceDataRepository referenceData,
    ILogger<TemplateImporter> logger)
{
    /// <summary>SHA-256 over the UTF-8 text with line endings normalised, so a checkout on Windows hashes the same.</summary>
    public static byte[] Hash(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        return SHA256.HashData(Encoding.UTF8.GetBytes(json.Replace("\r\n", "\n", StringComparison.Ordinal)));
    }

    public async Task<TemplateImportResult> ImportAsync(string json, bool publish, long? actorUserId = null, CancellationToken cancellationToken = default)
    {
        var categories = await referenceData.ListCategoriesAsync(cancellationToken).ConfigureAwait(false);
        var industries = await referenceData.ListIndustriesAsync(cancellationToken).ConfigureAwait(false);
        var references = new TemplateReferenceData(
            categories.Select(c => c.Code).ToHashSet(StringComparer.Ordinal),
            industries.Select(i => i.Code).ToHashSet(StringComparer.Ordinal));

        var result = validator.Validate(json, references);
        if (!result.IsValid)
        {
            throw new TemplateValidationException(result.Errors);
        }

        var header = result.Document!.Template;
        var hash = Hash(json);
        var existing = await templates.FindAsync(header.Code, header.Version, cancellationToken).ConfigureAwait(false);
        if (existing is not null && existing.Status != TemplateVersionStatus.Draft)
        {
            if (existing.SourceHash.AsSpan().SequenceEqual(hash))
            {
                return new TemplateImportResult(header.Code, header.Version, existing.TemplateVersionId, TemplateImportOutcome.Unchanged);
            }

            LogPublishedVersionChanged(logger, header.Code, header.Version);
            throw new ImmutableRecordException();
        }

        var id = await templates.ImportAsync(json, hash, cancellationToken).ConfigureAwait(false);
        if (publish)
        {
            await templates.PublishAsync(id, actorUserId, cancellationToken).ConfigureAwait(false);
        }

        LogImported(logger, header.Code, header.Version, publish);
        return new TemplateImportResult(header.Code, header.Version, id, TemplateImportOutcome.Imported);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Template {Code} version {Version} imported (published: {Published}).")]
    private static partial void LogImported(ILogger logger, string code, int version, bool published);

    [LoggerMessage(Level = LogLevel.Error, Message = "Template {Code} version {Version} is already published with different content. Give the change a new version number.")]
    private static partial void LogPublishedVersionChanged(ILogger logger, string code, int version);
}
