using Booker.Application.Management;
using Booker.Domain.Management;
using Booker.Infrastructure.Data;
using static Booker.Infrastructure.Repositories.ManagementMapping;

namespace Booker.Infrastructure.Repositories;

public sealed class CustomerRepository(IDatabaseExecutor db) : ICustomerRepository
{
    public async Task<PagedResult<CustomerSummary>> SearchAsync(int tenantId, string? search, bool includeArchived, int pageNumber, int pageSize, CancellationToken cancellationToken = default)
    {
        pageSize = Math.Clamp(pageSize, 1, ManagementRules.MaxPageSize);
        pageNumber = Math.Max(1, pageNumber);
        var (items, total) = await db.QueryMultipleAsync(KbProcedures.Customer.Search, async (reader, ct) =>
        {
            var rows = await reader.ReadAsync(r => new CustomerSummary(
                r.GetInt64("CustomerId"), r.GetGuid("PublicId"), r.GetString("DisplayName"), r.GetNullableString("Email"),
                r.GetNullableString("Phone"), r.GetBoolean("IsArchived")), ct).ConfigureAwait(false);
            var count = await reader.ReadSingleOrDefaultAsync(r => r.GetInt32("TotalCount"), ct).ConfigureAwait(false);
            return (rows, count);
        }, new ParameterBuilder()
            .Int("@TenantId", tenantId)
            .NVarChar("@Search", Clean(search), 200)
            .Bit("@IncludeArchived", includeArchived)
            .Int("@PageNumber", pageNumber)
            .Int("@PageSize", pageSize), cancellationToken).ConfigureAwait(false);
        return new PagedResult<CustomerSummary>(items, total, pageNumber, pageSize);
    }

    public Task<CustomerDetails?> GetAsync(int tenantId, long customerId, bool includeConfidentialNotes, CancellationToken cancellationToken = default) =>
        db.QueryMultipleAsync(KbProcedures.Customer.Get, async (reader, ct) =>
        {
            var customer = await reader.ReadSingleOrDefaultAsync(r => new Customer(
                r.GetInt64("CustomerId"), r.GetGuid("PublicId"), r.GetString("DisplayName"), r.GetNullableString("GivenName"),
                r.GetNullableString("FamilyName"), r.GetNullableString("Email"), r.GetNullableString("Phone"), r.GetNullableString("PreferredCulture"),
                r.GetBoolean("SmsReminders"), r.GetBoolean("EmailReminders"), r.GetBoolean("IsArchived"), r.GetUtcDateTime("CreatedUtc"),
                Address(r), r.GetBytes("RowVersion")) { AddressId = r.GetNullableInt64("AddressId") }, ct).ConfigureAwait(false);
            var contacts = await reader.ReadAsync(r => new CustomerContact(
                r.GetInt64("CustomerContactId"), r.GetEnum<ContactKind>("Kind"), r.GetNullableString("Label"), r.GetString("Value")), ct).ConfigureAwait(false);
            var notes = await reader.ReadAsync(r => new CustomerNote(
                r.GetInt64("CustomerNoteId"), r.GetString("Body"), r.GetBoolean("IsConfidential"), r.GetUtcDateTime("CreatedUtc"),
                r.GetInt64("CreatedByUserId"), r.GetNullableString("CreatedByName")), ct).ConfigureAwait(false);
            var recipients = await reader.ReadAsync(r => new ServiceRecipient(
                r.GetInt64("ServiceRecipientId"), r.GetGuid("PublicId"), r.GetString("RecipientTypeKey"), r.GetString("DisplayName"),
                r.GetBoolean("IsArchived"), r.GetBytes("RowVersion")), ct).ConfigureAwait(false);
            return customer is null ? null : new CustomerDetails(customer, contacts, notes, recipients);
        }, new ParameterBuilder().Int("@TenantId", tenantId).BigInt("@CustomerId", customerId).Bit("@IncludeConfidential", includeConfidentialNotes), cancellationToken);

    public Task<IReadOnlyList<HistoryEntry>> HistoryAsync(int tenantId, long customerId, int maxRows = 50, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.Customer.History,
            r => new HistoryEntry(r.GetInt64("AuditLogId"), r.GetString("Action"), r.GetUtcDateTime("CreatedUtc"), r.GetNullableString("ActorName")),
            new ParameterBuilder().Int("@TenantId", tenantId).BigInt("@CustomerId", customerId).Int("@MaxRows", maxRows), cancellationToken);

    public async Task<long> CreateAsync(Actor actor, CustomerInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var p = Common(ManagementMapping.Actor(actor), input).OutputBigInt("@CustomerId");
        await db.ExecuteNonQueryAsync(KbProcedures.Customer.Create, p, cancellationToken).ConfigureAwait(false);
        return p.GetOutput<long>("@CustomerId");
    }

    public async Task<byte[]> UpdateAsync(Actor actor, long customerId, byte[] expectedRowVersion, CustomerInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var p = Common(ManagementMapping.Actor(actor).BigInt("@CustomerId", customerId).Binary("@ExpectedRowVersion", expectedRowVersion, 8), input);
        var rowVersion = await db.QuerySingleAsync(KbProcedures.Customer.Update, r => r.GetBytes("RowVersion"), p, cancellationToken).ConfigureAwait(false);
        return RowVersionOrThrow(rowVersion, KbProcedures.Customer.Update);
    }

    private static ParameterBuilder Common(ParameterBuilder p, CustomerInput input) => p
        .NVarChar("@DisplayName", input.DisplayName.Trim(), 200)
        .NVarChar("@GivenName", Clean(input.GivenName), 100)
        .NVarChar("@FamilyName", Clean(input.FamilyName), 100)
        .NVarChar("@Email", Clean(input.Email), 256)
        .NVarChar("@Phone", Clean(input.Phone), 40)
        .VarChar("@PreferredCulture", Clean(input.PreferredCulture), 10)
        .Bit("@SmsReminders", input.SmsReminders)
        .Bit("@EmailReminders", input.EmailReminders)
        .AddressParameters(input.Address);

    public Task SetArchivedAsync(Actor actor, long customerId, bool isArchived, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.Customer.SetArchived,
            ManagementMapping.Actor(actor).BigInt("@CustomerId", customerId).Bit("@IsArchived", isArchived), cancellationToken);

    public async Task<long> AddContactAsync(Actor actor, long customerId, ContactKind kind, string? label, string value, CancellationToken cancellationToken = default)
    {
        var p = ManagementMapping.Actor(actor)
            .BigInt("@CustomerId", customerId)
            .VarChar("@Kind", kind.ToString(), 10)
            .NVarChar("@Label", Clean(label), 100)
            .NVarChar("@Value", value.Trim(), 256)
            .OutputBigInt("@CustomerContactId");
        await db.ExecuteNonQueryAsync(KbProcedures.CustomerContact.Add, p, cancellationToken).ConfigureAwait(false);
        return p.GetOutput<long>("@CustomerContactId");
    }

    public Task RemoveContactAsync(Actor actor, long customerContactId, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.CustomerContact.Remove,
            ManagementMapping.Actor(actor).BigInt("@CustomerContactId", customerContactId), cancellationToken);

    public async Task<long> AddNoteAsync(Actor actor, long customerId, string body, bool isConfidential, CancellationToken cancellationToken = default)
    {
        var p = ManagementMapping.Actor(actor)
            .BigInt("@CustomerId", customerId)
            .NVarChar("@Body", body.Trim(), 4000)
            .Bit("@IsConfidential", isConfidential)
            .OutputBigInt("@CustomerNoteId");
        await db.ExecuteNonQueryAsync(KbProcedures.CustomerNote.Add, p, cancellationToken).ConfigureAwait(false);
        return p.GetOutput<long>("@CustomerNoteId");
    }

    public Task RemoveNoteAsync(Actor actor, long customerNoteId, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.CustomerNote.Remove,
            ManagementMapping.Actor(actor).BigInt("@CustomerNoteId", customerNoteId), cancellationToken);

    public async Task<long> CreateRecipientAsync(Actor actor, long customerId, string recipientTypeKey, string displayName, CancellationToken cancellationToken = default)
    {
        var p = ManagementMapping.Actor(actor)
            .BigInt("@CustomerId", customerId)
            .VarChar("@RecipientTypeKey", recipientTypeKey, 50)
            .NVarChar("@DisplayName", displayName.Trim(), 200)
            .OutputBigInt("@ServiceRecipientId");
        await db.ExecuteNonQueryAsync(KbProcedures.ServiceRecipient.Create, p, cancellationToken).ConfigureAwait(false);
        return p.GetOutput<long>("@ServiceRecipientId");
    }

    public async Task<byte[]> UpdateRecipientAsync(Actor actor, long serviceRecipientId, byte[] expectedRowVersion, string displayName, bool isArchived, CancellationToken cancellationToken = default)
    {
        var p = ManagementMapping.Actor(actor)
            .BigInt("@ServiceRecipientId", serviceRecipientId)
            .Binary("@ExpectedRowVersion", expectedRowVersion, 8)
            .NVarChar("@DisplayName", displayName.Trim(), 200)
            .Bit("@IsArchived", isArchived);
        var rowVersion = await db.QuerySingleAsync(KbProcedures.ServiceRecipient.Update, r => r.GetBytes("RowVersion"), p, cancellationToken).ConfigureAwait(false);
        return RowVersionOrThrow(rowVersion, KbProcedures.ServiceRecipient.Update);
    }
}
