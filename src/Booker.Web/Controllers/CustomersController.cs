using Booker.Application.Abstractions;
using Booker.Application.Booking;
using Booker.Application.Configuration;
using Booker.Application.Management;
using Booker.Application.Tenancy;
using Booker.Domain.Configuration;
using Booker.Domain.Exceptions;
using Booker.Domain.Management;
using Booker.Domain.Tenancy;
using Booker.Web.Authorization;
using Booker.Web.Configuration;
using Booker.Web.Localization;
using Booker.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;

namespace Booker.Web.Controllers;

/// <summary>
/// Customers: search, details, contacts, notes, preferences, service recipients and history. Reading needs
/// Customers.View; every change needs Customers.Manage (checked here and again by the stored procedures).
/// </summary>
[RequirePermission(Permissions.CustomersView)]
public sealed class CustomersController(
    ITenantContext tenant,
    CurrentConfiguration configuration,
    ICustomFieldRepository customFields,
    IStringLocalizer<SharedResource> localizer,
    ICustomerRepository customers,
    IOptions<TenancyOptions> tenancy,
    IBookingConfigurationProvider bookingConfiguration,
    PackageService packages) : ManagementControllerBase(tenant, configuration, customFields, localizer)
{
    private const int PageSize = 25;

    private bool CanManage => Tenant.HasPermission(Permissions.CustomersManage);

    [HttpGet("/app/customers")]
    public async Task<IActionResult> Index([FromQuery] string? q, [FromQuery] bool archived, [FromQuery] int page = 1, CancellationToken cancellationToken = default) =>
        View(new CustomerListModel
        {
            Page = await customers.SearchAsync(Tenant.TenantId, q, archived, Math.Max(1, page), PageSize, cancellationToken).ConfigureAwait(false),
            Search = q,
            IncludeArchived = archived,
            CanManage = CanManage,
        });

    [HttpGet("/app/customers/new")]
    [RequirePermission(Permissions.CustomersManage)]
    public async Task<IActionResult> New(CancellationToken cancellationToken) =>
        View("Details", await PageAsync(new CustomerForm(), null, cancellationToken).ConfigureAwait(false));

    [HttpPost("/app/customers/new")]
    [RequirePermission(Permissions.CustomersManage)]
    public Task<IActionResult> Create([Bind(Prefix = "Form")] CustomerForm form, CancellationToken cancellationToken) => SaveAsync(null, form, cancellationToken);

    [HttpGet("/app/customers/{id:long}")]
    public async Task<IActionResult> Details(long id, CancellationToken cancellationToken)
    {
        var details = await customers.GetAsync(Tenant.TenantId, id, CanManage, cancellationToken).ConfigureAwait(false);
        if (details is null)
        {
            return NotFound();
        }

        var c = details.Customer;
        return View(await PageAsync(new CustomerForm
        {
            CustomerId = c.CustomerId,
            RowVersion = RowVersionText(c.RowVersion),
            DisplayName = c.DisplayName,
            GivenName = c.GivenName,
            FamilyName = c.FamilyName,
            Email = c.Email,
            Phone = c.Phone,
            PreferredCulture = c.PreferredCulture,
            SmsReminders = c.SmsReminders,
            EmailReminders = c.EmailReminders,
            Address = AddressInput.From(c.Address),
            Fields = await FieldValuesAsync(FieldEntity.Customer, c.CustomerId, cancellationToken).ConfigureAwait(false),
        }, details, cancellationToken).ConfigureAwait(false));
    }

    [HttpPost("/app/customers/{id:long}")]
    [RequirePermission(Permissions.CustomersManage)]
    public Task<IActionResult> Update(long id, [Bind(Prefix = "Form")] CustomerForm form, CancellationToken cancellationToken) => SaveAsync(id, form, cancellationToken);

    [HttpPost("/app/customers/{id:long}/archive")]
    [RequirePermission(Permissions.CustomersManage)]
    public async Task<IActionResult> Archive(long id, [FromForm] bool archived, CancellationToken cancellationToken)
    {
        await customers.SetArchivedAsync(Actor, id, archived, cancellationToken).ConfigureAwait(false);
        Toast(archived ? "Customers.Archived" : "Customers.Restored");
        return Redirect($"/app/customers/{id}");
    }

    [HttpPost("/app/customers/{id:long}/contacts")]
    [RequirePermission(Permissions.CustomersManage)]
    public async Task<IActionResult> AddContact(long id, [FromForm] ContactKind kind, [FromForm] string? label, [FromForm] string? value, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim().Length > 256 || (label?.Trim().Length ?? 0) > 100 || !Enum.IsDefined(kind)
            || (kind == ContactKind.Email && !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(value.Trim())))
        {
            Toast("Error.ContactInvalid");
            return Redirect($"/app/customers/{id}#contacts");
        }

        await customers.AddContactAsync(Actor, id, kind, label, value, cancellationToken).ConfigureAwait(false);
        Toast("Contacts.Added");
        return Redirect($"/app/customers/{id}#contacts");
    }

    [HttpPost("/app/customers/{id:long}/contacts/{contactId:long}/remove")]
    [RequirePermission(Permissions.CustomersManage)]
    public async Task<IActionResult> RemoveContact(long id, long contactId, CancellationToken cancellationToken)
    {
        await customers.RemoveContactAsync(Actor, contactId, cancellationToken).ConfigureAwait(false);
        Toast("Contacts.Removed");
        return Redirect($"/app/customers/{id}#contacts");
    }

    [HttpPost("/app/customers/{id:long}/notes")]
    [RequirePermission(Permissions.CustomersManage)]
    public async Task<IActionResult> AddNote(long id, [FromForm] string? body, [FromForm] bool confidential, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(body) || body.Trim().Length > 4000)
        {
            Toast("Error.NoteInvalid");
            return Redirect($"/app/customers/{id}#notes");
        }

        await customers.AddNoteAsync(Actor, id, body, confidential, cancellationToken).ConfigureAwait(false);
        Toast("Notes.Added");
        return Redirect($"/app/customers/{id}#notes");
    }

    [HttpPost("/app/customers/{id:long}/notes/{noteId:long}/remove")]
    [RequirePermission(Permissions.CustomersManage)]
    public async Task<IActionResult> RemoveNote(long id, long noteId, CancellationToken cancellationToken)
    {
        await customers.RemoveNoteAsync(Actor, noteId, cancellationToken).ConfigureAwait(false);
        Toast("Notes.Removed");
        return Redirect($"/app/customers/{id}#notes");
    }

    [HttpPost("/app/customers/{id:long}/recipients")]
    [RequirePermission(Permissions.CustomersManage)]
    public async Task<IActionResult> AddRecipient(long id, [FromForm] string? displayName, [FromForm(Name = "Fields")] Dictionary<string, string?>? fields, CancellationToken cancellationToken)
    {
        var features = await FeaturesAsync(cancellationToken).ConfigureAwait(false);
        if (!features.UsesServiceRecipients || features.RecipientTypeKey is null)
        {
            return NotFound();
        }

        var values = ReadFields(await FieldDefinitionsAsync(FieldEntity.ServiceRecipient, cancellationToken).ConfigureAwait(false), fields ?? []);
        if (string.IsNullOrWhiteSpace(displayName) || displayName.Trim().Length > 200 || !ModelState.IsValid)
        {
            Toast(ModelState.IsValid ? "Error.RecipientNameRequired" : "Error.RecipientFieldsInvalid");
            return Redirect($"/app/customers/{id}#recipients");
        }

        await InTransactionAsync(async () =>
        {
            var recipientId = await customers.CreateRecipientAsync(Actor, id, features.RecipientTypeKey, displayName, cancellationToken).ConfigureAwait(false);
            await SaveFieldsAsync(recipientId, values, cancellationToken).ConfigureAwait(false);
            return recipientId;
        }, cancellationToken).ConfigureAwait(false);
        Toast("Recipients.Added");
        return Redirect($"/app/customers/{id}#recipients");
    }

    [HttpPost("/app/customers/{id:long}/recipients/{recipientId:long}")]
    [RequirePermission(Permissions.CustomersManage)]
    public async Task<IActionResult> UpdateRecipient(long id, long recipientId, [FromForm] string? displayName, [FromForm] bool archived, [FromForm] string? rowVersion,
        [FromForm(Name = "Fields")] Dictionary<string, string?>? fields, CancellationToken cancellationToken)
    {
        var version = ParseRowVersion(rowVersion);
        if (version is null)
        {
            return BadRequest();
        }

        var values = ReadFields(await FieldDefinitionsAsync(FieldEntity.ServiceRecipient, cancellationToken).ConfigureAwait(false), fields ?? []);
        if (string.IsNullOrWhiteSpace(displayName) || displayName.Trim().Length > 200 || !ModelState.IsValid)
        {
            Toast(ModelState.IsValid ? "Error.RecipientNameRequired" : "Error.RecipientFieldsInvalid");
            return Redirect($"/app/customers/{id}#recipients");
        }

        // The recipient must belong to this customer in this business before its field values are written.
        var details = await customers.GetAsync(Tenant.TenantId, id, false, cancellationToken).ConfigureAwait(false);
        if (details is null || details.Recipients.All(r => r.ServiceRecipientId != recipientId))
        {
            return NotFound();
        }

        try
        {
            await InTransactionAsync(async () =>
            {
                await customers.UpdateRecipientAsync(Actor, recipientId, version, displayName, archived, cancellationToken).ConfigureAwait(false);
                await SaveFieldsAsync(recipientId, values, cancellationToken).ConfigureAwait(false);
                return recipientId;
            }, cancellationToken).ConfigureAwait(false);
            Toast("Recipients.Saved");
        }
        catch (ConcurrencyConflictException)
        {
            Toast("Error.ConcurrencyConflict");
        }

        return Redirect($"/app/customers/{id}#recipients");
    }

    private async Task<IActionResult> SaveAsync(long? id, CustomerForm form, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(form);
        byte[]? rowVersion = null;
        if (id is not null && (rowVersion = ParseRowVersion(form.RowVersion)) is null)
        {
            return BadRequest();
        }

        var features = await FeaturesAsync(cancellationToken).ConfigureAwait(false);
        var definitions = await FieldDefinitionsAsync(FieldEntity.Customer, cancellationToken).ConfigureAwait(false);
        var fieldValues = ReadFields(definitions, form.Fields);
        if (form.PreferredCulture is not null && !tenancy.Value.SupportedCultures.Contains(form.PreferredCulture))
        {
            AddError("CultureNotSupported");
        }

        if (features.UsesCustomerPremises && features.CustomerAddressRequired && form.Address.IsEmpty)
        {
            AddError("AddressRequired");
        }

        if (ModelState.IsValid)
        {
            var input = form.ToInput(features.UsesCustomerPremises);
            if (!features.UsesCustomerPremises && id is not null)
            {
                // The address is hidden for this business: keep whatever is stored rather than clearing it.
                var existing = await customers.GetAsync(Tenant.TenantId, id.Value, false, cancellationToken).ConfigureAwait(false);
                input = input with { Address = existing?.Customer.Address };
            }

            try
            {
                var customerId = await InTransactionAsync(async () =>
                {
                    var savedId = id ?? await customers.CreateAsync(Actor, input, cancellationToken).ConfigureAwait(false);
                    if (id is not null)
                    {
                        await customers.UpdateAsync(Actor, savedId, rowVersion!, input, cancellationToken).ConfigureAwait(false);
                    }

                    await SaveFieldsAsync(savedId, fieldValues, cancellationToken).ConfigureAwait(false);
                    return savedId;
                }, cancellationToken).ConfigureAwait(false);
                Toast("Customers.Saved");
                return Redirect($"/app/customers/{customerId}");
            }
            catch (BookerException ex) when (TryHandle(ex))
            {
            }
        }

        CustomerDetails? details = null;
        if (id is not null && (details = await customers.GetAsync(Tenant.TenantId, id.Value, CanManage, cancellationToken).ConfigureAwait(false)) is null)
        {
            return NotFound();
        }

        form.CustomerId = id;
        return View("Details", await PageAsync(form, details, cancellationToken).ConfigureAwait(false));
    }

    private async Task<CustomerPageModel> PageAsync(CustomerForm form, CustomerDetails? details, CancellationToken cancellationToken)
    {
        var features = await FeaturesAsync(cancellationToken).ConfigureAwait(false);
        return new CustomerPageModel
        {
            Form = form,
            Details = details,
            History = details is not null && features.UsesCustomerHistory
                ? await customers.HistoryAsync(Tenant.TenantId, details.Customer.CustomerId, cancellationToken: cancellationToken).ConfigureAwait(false)
                : [],
            Features = features,
            FieldDefinitions = await FieldDefinitionsAsync(FieldEntity.Customer, cancellationToken).ConfigureAwait(false),
            RecipientFieldDefinitions = features.UsesServiceRecipients
                ? await FieldDefinitionsAsync(FieldEntity.ServiceRecipient, cancellationToken).ConfigureAwait(false)
                : [],
            RecipientValues = await RecipientValuesAsync(features, details, cancellationToken).ConfigureAwait(false),
            Cultures = [.. tenancy.Value.SupportedCultures],
            CanManage = CanManage,
            Packages = await PackagesAsync(details, cancellationToken).ConfigureAwait(false),
        };
    }

    /// <summary>The customer's prepaid packages, when the business sells session packages.</summary>
    private async Task<CustomerPackagesModel?> PackagesAsync(CustomerDetails? details, CancellationToken cancellationToken)
    {
        if (details is null || !(await bookingConfiguration.GetAsync(Tenant.TenantId, cancellationToken).ConfigureAwait(false)).SessionPackages)
        {
            return null;
        }

        return new CustomerPackagesModel
        {
            Owned = await packages.ListForCustomerAsync(Tenant.TenantId, details.Customer.CustomerId, cancellationToken).ConfigureAwait(false),
            ForSale = [.. (await packages.ListPackagesAsync(Tenant.TenantId, cancellationToken).ConfigureAwait(false)).Where(p => p.IsActive)],
        };
    }

    private async Task<Dictionary<long, Dictionary<string, string?>>> RecipientValuesAsync(ManagementFeatures features, CustomerDetails? details, CancellationToken cancellationToken)
    {
        var values = new Dictionary<long, Dictionary<string, string?>>();
        if (!features.UsesServiceRecipients || details is null)
        {
            return values;
        }

        foreach (var recipient in details.Recipients)
        {
            values[recipient.ServiceRecipientId] = await FieldValuesAsync(FieldEntity.ServiceRecipient, recipient.ServiceRecipientId, cancellationToken).ConfigureAwait(false);
        }

        return values;
    }
}
