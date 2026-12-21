using Booker.Application.Management;
using Booker.Domain.Management;
using Booker.Infrastructure.Data;

namespace Booker.Infrastructure.Repositories;

/// <summary>Shared column mapping and parameters for the business-management repositories.</summary>
internal static class ManagementMapping
{
    public static PostalAddress? Address(DbRecord r) =>
        r.IsNull("AddressLine1")
            ? null
            : new PostalAddress(
                r.GetString("AddressLine1"),
                r.GetNullableString("AddressLine2"),
                r.GetNullableString("City") ?? string.Empty,
                r.GetNullableString("Region"),
                r.GetNullableString("PostalCode"),
                r.GetNullableString("CountryCode") ?? string.Empty);

    public static WeeklyInterval Interval(DbRecord r) =>
        new(r.GetByte("DayOfWeek"), r.GetTimeOnly("StartLocal"), r.GetTimeOnly("EndLocal"), r.GetEnum<IntervalKind>("Kind"));

    public static int Id32(DbRecord r) => r.GetInt32("Id");

    public static ParameterBuilder Actor(Actor actor) =>
        new ParameterBuilder().Int("@TenantId", actor.TenantId).BigInt("@ActorUserId", actor.UserId);

    /// <summary>Adds the six address parameters. A null address (or one without a first line) clears the stored address.</summary>
    public static ParameterBuilder AddressParameters(this ParameterBuilder p, PostalAddress? address)
    {
        var line1 = string.IsNullOrWhiteSpace(address?.Line1) ? null : address!.Line1.Trim();
        return p.NVarChar("@AddressLine1", line1, 200)
            .NVarChar("@AddressLine2", line1 is null ? null : Clean(address!.Line2), 200)
            .NVarChar("@City", line1 is null ? null : Clean(address!.City), 100)
            .NVarChar("@Region", line1 is null ? null : Clean(address!.Region), 100)
            .NVarChar("@PostalCode", line1 is null ? null : Clean(address!.PostalCode), 20)
            .Char("@CountryCode", line1 is null ? null : Clean(address!.CountryCode)?.ToUpperInvariant(), 2);
    }

    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static byte[] RowVersionOrThrow(byte[]? rowVersion, StoredProcedure procedure) =>
        rowVersion ?? throw new InvalidOperationException($"{procedure} returned no row version.");
}
