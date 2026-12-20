using Booker.Domain.Exceptions;
using Booker.Domain.Tenancy;
using Microsoft.Extensions.Options;

namespace Booker.Application.Tenancy;

public sealed record RegisterBusinessCommand(string BusinessName, string? Slug, string TimeZoneId, string Culture, string CurrencyCode);

public sealed record RegisteredBusiness(int TenantId, Guid PublicId, string Slug);

/// <summary>Creates businesses. Every new business starts on the Free plan (applied in Phase 9).</summary>
public sealed class TenantRegistrationService(ITenantRepository tenants, IOptions<TenancyOptions> options)
{
    private const int MaxSlugAttempts = 50;

    public async Task<RegisteredBusiness> RegisterAsync(RegisterBusinessCommand command, long ownerUserId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var name = command.BusinessName?.Trim() ?? string.Empty;
        if (name.Length is < 2 or > 200)
        {
            throw new DomainValidationException("BusinessNameInvalid");
        }

        if (!Currencies.IsSupported(command.CurrencyCode))
        {
            throw new DomainValidationException("CurrencyNotSupported");
        }

        if (!options.Value.SupportedCultures.Contains(command.Culture, StringComparer.Ordinal))
        {
            throw new DomainValidationException("CultureNotSupported");
        }

        if (!IsKnownTimeZone(command.TimeZoneId))
        {
            throw new DomainValidationException("TimeZoneInvalid");
        }

        var slug = await ChooseSlugAsync(name, command.Slug, cancellationToken).ConfigureAwait(false);
        var created = await tenants.CreateAsync(
            new NewTenant(slug, name, command.TimeZoneId, command.Culture, command.CurrencyCode),
            ownerUserId,
            cancellationToken).ConfigureAwait(false);

        return new RegisteredBusiness(created.TenantId, created.PublicId, slug);
    }

    private async Task<string> ChooseSlugAsync(string name, string? requested, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(requested))
        {
            var slug = requested.Trim().ToLowerInvariant();
            if (!BusinessSlug.IsValid(slug))
            {
                throw new DomainValidationException("SlugInvalid");
            }

            if (!await tenants.IsSlugAvailableAsync(slug, cancellationToken).ConfigureAwait(false))
            {
                throw new DomainValidationException("SlugUnavailable");
            }

            return slug;
        }

        var baseSlug = BusinessSlug.FromName(name);
        for (var attempt = 1; attempt <= MaxSlugAttempts; attempt++)
        {
            var candidate = attempt == 1 ? baseSlug : BusinessSlug.WithSuffix(baseSlug, attempt);
            if (await tenants.IsSlugAvailableAsync(candidate, cancellationToken).ConfigureAwait(false))
            {
                return candidate;
            }
        }

        return BusinessSlug.WithSuffix(baseSlug, Random.Shared.Next(1000, 999999));
    }

    public static bool IsKnownTimeZone(string? timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId))
        {
            return false;
        }

        return TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out var zone) && zone.HasIanaId;
    }
}
