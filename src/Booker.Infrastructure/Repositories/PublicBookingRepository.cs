using Booker.Application.PublicBooking;
using Booker.Infrastructure.Data;

namespace Booker.Infrastructure.Repositories;

public sealed class PublicBookingRepository(IDatabaseExecutor db) : IPublicBookingRepository
{
    public Task<PublicBusiness?> FindBusinessAsync(string slug, CancellationToken cancellationToken = default) =>
        db.QuerySingleAsync(KbProcedures.Tenant.GetPublicProfileBySlug, r => new PublicBusiness(
                r.GetInt32("TenantId"), r.GetGuid("PublicId"), r.GetString("Slug"), r.GetString("DisplayName"), r.GetString("TimeZoneId"),
                r.GetString("DefaultCulture"), r.GetString("CurrencyCode")),
            new ParameterBuilder().VarChar("@Slug", slug, 80), cancellationToken);

    public async Task<PublicCustomerIds> SaveCustomerAsync(int tenantId, PublicCustomerInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var p = new ParameterBuilder()
            .Int("@TenantId", tenantId)
            .NVarChar("@DisplayName", input.Name, 200)
            .NVarChar("@Email", input.Email, 256)
            .NVarChar("@Phone", input.Phone, 40)
            .VarChar("@PreferredCulture", input.Culture, 10)
            .NVarChar("@AddressLine1", input.Address?.Line1, 200)
            .NVarChar("@AddressLine2", input.Address?.Line2, 200)
            .NVarChar("@City", input.Address?.City, 100)
            .NVarChar("@PostalCode", input.Address?.PostalCode, 20)
            .Char("@CountryCode", input.Address?.CountryCode, 2)
            .VarChar("@RecipientTypeKey", input.RecipientTypeKey, 50)
            .NVarChar("@RecipientName", input.RecipientName, 200)
            .OutputBigInt("@CustomerId")
            .OutputBigInt("@AddressId")
            .OutputBigInt("@ServiceRecipientId");
        await db.ExecuteNonQueryAsync(KbProcedures.Customer.SavePublic, p, cancellationToken).ConfigureAwait(false);
        return new PublicCustomerIds(p.GetOutput<long>("@CustomerId"), p.GetOutput<long?>("@AddressId"), p.GetOutput<long?>("@ServiceRecipientId"));
    }

    public Task<IReadOnlyList<PublicSession>> ListSessionsAsync(int tenantId, int serviceId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.Appointment.ListPublicSessions, r => new PublicSession(
                r.GetInt64("AppointmentId"), r.GetGuid("PublicId"), r.GetUtcDateTime("StartUtc"), r.GetUtcDateTime("EndUtc"), r.GetInt32("Capacity"),
                r.GetInt32("PlacesTaken"), r.GetNullableString("StaffName")),
            new ParameterBuilder().Int("@TenantId", tenantId).Int("@ServiceId", serviceId).DateTime2("@FromUtc", fromUtc).DateTime2("@ToUtc", toUtc),
            cancellationToken);
}
