using Booker.Application.Configuration;
using Booker.Application.Management;
using Booker.Application.Templates;
using Booker.Domain.Configuration;
using Booker.Domain.Exceptions;
using Booker.Domain.Management;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>
/// Phase 3: create, read and update for every business-management aggregate through the real procedures, and the
/// cross-tenant attacks against each one (another business's ids, or acting in a business you are not a member of).
/// </summary>
public sealed class BusinessManagementTests(SqlServerFixture sql)
{
    private static readonly TimeOnly Nine = new(9, 0);
    private static readonly TimeOnly Five = new(17, 0);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IServiceProvider Services => sql.Web.Services;

    private static Actor ActorOf(TestOwner owner) => new(owner.TenantId, owner.UserId);

    private static T Get<T>(IServiceScope scope) where T : notnull => scope.ServiceProvider.GetRequiredService<T>();

    // ------------------------------------------------------------------ Locations

    [Fact]
    public async Task Locations_can_be_created_read_updated_with_hours_and_closures()
    {
        var owner = await TestData.CreateOwnerAsync(Services, "Location Owner");
        using var scope = Services.CreateScope();
        var locations = Get<ILocationRepository>(scope);
        var actor = ActorOf(owner);

        var id = await locations.CreateAsync(actor, new LocationInput("High Street", "Europe/London", "01234 567890", 0,
            new PostalAddress("1 High Street", null, "York", null, "YO1 1AA", "gb")), Ct);
        await locations.ReplaceOpeningHoursAsync(actor, id, ManagementFeatures.DefaultWeek().ToList(), Ct);
        var closureId = await locations.AddClosureAsync(actor, id, new DateOnly(2099, 12, 25), new DateOnly(2099, 12, 26), "Christmas", Ct);

        var details = (await locations.GetAsync(owner.TenantId, id, Ct))!;
        Assert.Equal("High Street", details.Location.Name);
        Assert.Equal("GB", details.Location.Address!.CountryCode);
        Assert.Equal(5, details.OpeningHours.Count);
        Assert.Equal(Nine, details.OpeningHours[0].Start);
        Assert.Equal(closureId, Assert.Single(details.Closures).LocationClosureId);

        var rowVersion = await locations.UpdateAsync(actor, id, details.Location.RowVersion,
            new LocationInput("Market Square", "Europe/Paris", null, 1, null), Ct);
        var updated = (await locations.GetAsync(owner.TenantId, id, Ct))!.Location;
        Assert.Equal("Market Square", updated.Name);
        Assert.Equal("Europe/Paris", updated.TimeZoneId);
        Assert.Null(updated.Address);
        Assert.Equal(rowVersion, updated.RowVersion);

        await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            locations.UpdateAsync(actor, id, details.Location.RowVersion, new LocationInput("Stale", "Europe/London", null, 0, null), Ct));

        await locations.RemoveClosureAsync(actor, closureId, Ct);
        Assert.Empty((await locations.GetAsync(owner.TenantId, id, Ct))!.Closures);
        Assert.Single(await locations.ListAsync(owner.TenantId, cancellationToken: Ct));
    }

    [Fact]
    public async Task Overlapping_opening_hours_are_refused_by_the_database()
    {
        var owner = await TestData.CreateOwnerAsync(Services, "Overlap Owner");
        using var scope = Services.CreateScope();
        var locations = Get<ILocationRepository>(scope);
        var id = await locations.CreateAsync(ActorOf(owner), new LocationInput("Main", "Europe/London", null, 0, null), Ct);

        await Assert.ThrowsAsync<DomainValidationException>(() => locations.ReplaceOpeningHoursAsync(ActorOf(owner), id,
            [new WeeklyInterval(1, Nine, Five), new WeeklyInterval(1, new TimeOnly(16, 0), new TimeOnly(18, 0))], Ct));
    }

    [Fact]
    public async Task Another_business_cannot_read_or_change_a_location()
    {
        var (victim, attacker) = await TwoOwnersAsync();
        using var scope = Services.CreateScope();
        var locations = Get<ILocationRepository>(scope);
        var id = await locations.CreateAsync(ActorOf(victim), new LocationInput("Victim HQ", "Europe/London", null, 0, null), Ct);
        var closureId = await locations.AddClosureAsync(ActorOf(victim), id, new DateOnly(2099, 1, 1), new DateOnly(2099, 1, 2), null, Ct);
        var rowVersion = (await locations.GetAsync(victim.TenantId, id, Ct))!.Location.RowVersion;

        Assert.Null(await locations.GetAsync(attacker.TenantId, id, Ct));
        Assert.Empty(await locations.ListAsync(attacker.TenantId, cancellationToken: Ct));
        await Assert.ThrowsAsync<NotFoundException>(() =>
            locations.UpdateAsync(ActorOf(attacker), id, rowVersion, new LocationInput("Pwned", "Europe/London", null, 0, null), Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => locations.ReplaceOpeningHoursAsync(ActorOf(attacker), id, [], Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => locations.RemoveClosureAsync(ActorOf(attacker), closureId, Ct));

        // Naming the victim's tenant while acting as the attacker is refused by the permission check.
        var forged = new Actor(victim.TenantId, attacker.UserId);
        await Assert.ThrowsAsync<TenantAccessDeniedException>(() =>
            locations.UpdateAsync(forged, id, rowVersion, new LocationInput("Pwned", "Europe/London", null, 0, null), Ct));
        await Assert.ThrowsAsync<TenantAccessDeniedException>(() =>
            locations.CreateAsync(forged, new LocationInput("Planted", "Europe/London", null, 0, null), Ct));

        Assert.Equal("Victim HQ", (await locations.GetAsync(victim.TenantId, id, Ct))!.Location.Name);
    }

    // ------------------------------------------------------------------ Staff

    [Fact]
    public async Task Staff_can_be_created_with_hours_breaks_time_off_services_and_locations()
    {
        var owner = await TestData.CreateOwnerAsync(Services, "Staff Owner");
        using var scope = Services.CreateScope();
        var actor = ActorOf(owner);
        var staff = Get<IStaffRepository>(scope);
        var locationId = await Get<ILocationRepository>(scope).CreateAsync(actor, new LocationInput("Only", "Europe/London", null, 0, null), Ct);
        var serviceId = await Get<IServiceRepository>(scope).CreateAsync(actor, SimpleService("Cut"), Ct);

        var id = await staff.CreateAsync(actor, new StaffInput("Alex", "alex@example.test", null, "purple", true, 0, owner.UserId), Ct);
        await staff.ReplaceAvailabilityAsync(actor, id,
            [new WeeklyInterval(2, Nine, Five), new WeeklyInterval(2, new TimeOnly(12, 0), new TimeOnly(13, 0), IntervalKind.Break)], Ct);
        var timeOffId = await staff.AddTimeOffAsync(actor, id, new DateTime(2099, 8, 1, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2099, 8, 8, 0, 0, 0, DateTimeKind.Utc), TimeOffKind.Holiday, "Summer", Ct);
        await staff.ReplaceServicesAsync(actor, id, [serviceId], Ct);

        var details = (await staff.GetAsync(owner.TenantId, id, Ct))!;
        Assert.Equal("Alex", details.Staff.DisplayName);
        Assert.Equal(owner.UserId, details.Staff.UserId);
        Assert.Equal("purple", details.Staff.ColourKey);
        Assert.Equal(2, details.Availability.Count);
        Assert.Contains(details.Availability, i => i.Kind == IntervalKind.Break);
        Assert.Equal(TimeOffKind.Holiday, Assert.Single(details.UpcomingTimeOff).Kind);
        Assert.Equal([serviceId], details.ServiceIds);
        Assert.Equal([locationId], details.LocationIds); // the only location is assigned automatically

        await staff.UpdateAsync(actor, id, details.Staff.RowVersion, new StaffInput("Alex B", null, null, "teal", false, 2, null, IsActive: false), Ct);
        Assert.Empty(await staff.ListAsync(owner.TenantId, cancellationToken: Ct));
        var inactive = Assert.Single(await staff.ListAsync(owner.TenantId, includeInactive: true, Ct));
        Assert.Equal(("Alex B", false, (long?)null), (inactive.DisplayName, inactive.IsBookable, inactive.UserId));

        await staff.RemoveTimeOffAsync(actor, timeOffId, Ct);
        await staff.ReplaceLocationsAsync(actor, id, [], Ct);
        var after = (await staff.GetAsync(owner.TenantId, id, Ct))!;
        Assert.Empty(after.UpcomingTimeOff);
        Assert.Empty(after.LocationIds);
    }

    [Fact]
    public async Task A_break_outside_working_hours_is_refused()
    {
        var owner = await TestData.CreateOwnerAsync(Services, "Break Owner");
        using var scope = Services.CreateScope();
        var staff = Get<IStaffRepository>(scope);
        var id = await staff.CreateAsync(ActorOf(owner), new StaffInput("Sam", null, null, "blue", true, 0, null), Ct);

        var ex = await Assert.ThrowsAsync<DomainValidationException>(() => staff.ReplaceAvailabilityAsync(ActorOf(owner), id,
            [new WeeklyInterval(3, Nine, Five), new WeeklyInterval(4, new TimeOnly(12, 0), new TimeOnly(13, 0), IntervalKind.Break)], Ct));
        Assert.Equal("BreakOutsideHours", ex.ReasonCode);
    }

    [Fact]
    public async Task Another_business_cannot_read_change_or_link_staff()
    {
        var (victim, attacker) = await TwoOwnersAsync();
        using var scope = Services.CreateScope();
        var staff = Get<IStaffRepository>(scope);
        var services = Get<IServiceRepository>(scope);
        var locations = Get<ILocationRepository>(scope);
        var victimStaff = await staff.CreateAsync(ActorOf(victim), new StaffInput("Victim", null, null, "blue", true, 0, null), Ct);
        var victimService = await services.CreateAsync(ActorOf(victim), SimpleService("Victim service"), Ct);
        var victimLocation = await locations.CreateAsync(ActorOf(victim), new LocationInput("Victim", "Europe/London", null, 0, null), Ct);
        var timeOff = await staff.AddTimeOffAsync(ActorOf(victim), victimStaff, new DateTime(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2099, 1, 2, 0, 0, 0, DateTimeKind.Utc), TimeOffKind.Other, null, Ct);
        var rowVersion = (await staff.GetAsync(victim.TenantId, victimStaff, Ct))!.Staff.RowVersion;
        var attackerStaff = await staff.CreateAsync(ActorOf(attacker), new StaffInput("Attacker", null, null, "red", true, 0, null), Ct);

        Assert.Null(await staff.GetAsync(attacker.TenantId, victimStaff, Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => staff.UpdateAsync(ActorOf(attacker), victimStaff, rowVersion,
            new StaffInput("Pwned", null, null, "blue", true, 0, null), Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => staff.ReplaceAvailabilityAsync(ActorOf(attacker), victimStaff, [], Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => staff.RemoveTimeOffAsync(ActorOf(attacker), timeOff, Ct));

        // The attacker's own staff member cannot be linked to the victim's service, location or user.
        await Assert.ThrowsAsync<NotFoundException>(() => staff.ReplaceServicesAsync(ActorOf(attacker), attackerStaff, [victimService], Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => staff.ReplaceLocationsAsync(ActorOf(attacker), attackerStaff, [victimLocation], Ct));
        await Assert.ThrowsAnyAsync<BookerException>(() => staff.CreateAsync(ActorOf(attacker),
            new StaffInput("Impostor", null, null, "blue", true, 0, victim.UserId), Ct));
        await Assert.ThrowsAsync<TenantAccessDeniedException>(() =>
            staff.CreateAsync(new Actor(victim.TenantId, attacker.UserId), new StaffInput("Planted", null, null, "blue", true, 0, null), Ct));
    }

    // ------------------------------------------------------------------ Services

    [Fact]
    public async Task Services_can_be_created_with_categories_pricing_buffers_and_requirements()
    {
        var owner = await TestData.CreateOwnerAsync(Services, "Service Owner");
        using var scope = Services.CreateScope();
        var actor = ActorOf(owner);
        var services = Get<IServiceRepository>(scope);
        var resources = Get<IResourceRepository>(scope);
        var categoryId = await services.SaveCategoryAsync(actor, null, "Colour", 1, Ct);
        var roomType = await resources.CreateTypeAsync(actor, "Room", "Room", false, 1, Ct);
        var staffId = await Get<IStaffRepository>(scope).CreateAsync(actor, new StaffInput("Jo", null, null, "green", true, 0, null), Ct);

        var id = await services.CreateAsync(actor, new ServiceInput(categoryId, "Full colour", "Roots to tips", 90, PricingMode.Fixed, 85.50m,
            10, 15, 1, "amber", true, 0,
            [new ServiceRequirement(RequirementKind.Staff, null, 1), new ServiceRequirement(RequirementKind.Resource, roomType, 1)]), Ct);
        await services.ReplaceStaffAsync(actor, id, [staffId], Ct);

        var details = (await services.GetAsync(owner.TenantId, id, Ct))!;
        Assert.Equal(("Full colour", "Colour", 90, 85.50m, "GBP"), (details.Service.Name, details.Service.CategoryName, details.Service.DurationMinutes, details.Service.PriceAmount, details.Service.CurrencyCode));
        Assert.Equal((10, 15), (details.Service.PreparationMinutes, details.Service.CleanupMinutes));
        Assert.Equal(2, details.Requirements.Count);
        Assert.Equal(roomType, details.Requirements[1].ResourceTypeId);
        Assert.Equal([staffId], details.StaffIds);
        Assert.Equal(1, Assert.Single(await services.ListAsync(owner.TenantId, cancellationToken: Ct)).StaffCount);

        await services.UpdateAsync(actor, id, details.Service.RowVersion, new ServiceInput(null, "Free consult", null, 15, PricingMode.Free, 20m,
            0, 0, 1, "blue", false, 0, [new ServiceRequirement(RequirementKind.Staff, null, 1)]), Ct);
        var updated = (await services.GetAsync(owner.TenantId, id, Ct))!;
        Assert.Null(updated.Service.PriceAmount); // free services never keep a price
        Assert.Null(updated.Service.ServiceCategoryId);
        Assert.False(updated.Service.IsOnlineBookable);
        Assert.Single(updated.Requirements);

        await services.DeleteCategoryAsync(actor, categoryId, Ct);
        Assert.Empty(await services.ListCategoriesAsync(owner.TenantId, Ct));
    }

    [Fact]
    public async Task Another_business_cannot_read_or_change_services_or_use_its_resource_types()
    {
        var (victim, attacker) = await TwoOwnersAsync();
        using var scope = Services.CreateScope();
        var services = Get<IServiceRepository>(scope);
        var victimService = await services.CreateAsync(ActorOf(victim), SimpleService("Victim service"), Ct);
        var victimCategory = await services.SaveCategoryAsync(ActorOf(victim), null, "Victim category", 0, Ct);
        var victimType = await Get<IResourceRepository>(scope).CreateTypeAsync(ActorOf(victim), "Bay", "Bay", false, 1, Ct);
        var victimStaff = await Get<IStaffRepository>(scope).CreateAsync(ActorOf(victim), new StaffInput("Victim", null, null, "blue", true, 0, null), Ct);
        var rowVersion = (await services.GetAsync(victim.TenantId, victimService, Ct))!.Service.RowVersion;
        var attackerService = await services.CreateAsync(ActorOf(attacker), SimpleService("Mine"), Ct);

        Assert.Null(await services.GetAsync(attacker.TenantId, victimService, Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => services.UpdateAsync(ActorOf(attacker), victimService, rowVersion, SimpleService("Pwned"), Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => services.SaveCategoryAsync(ActorOf(attacker), victimCategory, "Pwned", 0, Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => services.DeleteCategoryAsync(ActorOf(attacker), victimCategory, Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => services.CreateAsync(ActorOf(attacker), SimpleService("Cat") with { ServiceCategoryId = victimCategory }, Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => services.CreateAsync(ActorOf(attacker),
            SimpleService("Bay") with { Requirements = [new ServiceRequirement(RequirementKind.Resource, victimType, 1)] }, Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => services.ReplaceStaffAsync(ActorOf(attacker), attackerService, [victimStaff], Ct));
        await Assert.ThrowsAsync<TenantAccessDeniedException>(() =>
            services.CreateAsync(new Actor(victim.TenantId, attacker.UserId), SimpleService("Planted"), Ct));
    }

    // ------------------------------------------------------------------ Resources

    [Fact]
    public async Task Resources_can_be_created_with_types_capacity_availability_and_closures()
    {
        var owner = await TestData.CreateOwnerAsync(Services, "Resource Owner");
        using var scope = Services.CreateScope();
        var actor = ActorOf(owner);
        var resources = Get<IResourceRepository>(scope);
        var typeId = await resources.CreateTypeAsync(actor, "Studio", "Studio", false, 4, Ct);

        var id = await resources.CreateAsync(actor, new ResourceInput(typeId, null, "Studio A", 4, "pink", true, 0), Ct);
        await resources.ReplaceAvailabilityAsync(actor, id, [new WeeklyInterval(6, new TimeOnly(10, 0), new TimeOnly(22, 0))], Ct);
        var closureId = await resources.AddClosureAsync(actor, id, new DateTime(2099, 3, 1, 9, 0, 0, DateTimeKind.Utc),
            new DateTime(2099, 3, 1, 17, 0, 0, DateTimeKind.Utc), "Maintenance", Ct);

        var details = (await resources.GetAsync(owner.TenantId, id, Ct))!;
        Assert.Equal(("Studio A", 4, "Studio"), (details.Resource.Name, details.Resource.Capacity, details.Resource.TypeKey));
        Assert.Equal(6, Assert.Single(details.Availability).DayOfWeek);
        Assert.Equal(closureId, Assert.Single(details.UpcomingClosures).ResourceClosureId);

        await resources.UpdateAsync(actor, id, details.Resource.RowVersion, new ResourceInput(typeId, null, "Studio B", 6, "slate", false, 1), Ct);
        var updated = Assert.Single(await resources.ListAsync(owner.TenantId, cancellationToken: Ct));
        Assert.Equal(("Studio B", 6, false), (updated.Name, updated.Capacity, updated.IsBookable));
        Assert.Contains(await resources.ListTypesAsync(owner.TenantId, Ct), t => t.ResourceTypeId == typeId && t.DefaultCapacity == 4);

        await resources.RemoveClosureAsync(actor, closureId, Ct);
        Assert.Empty((await resources.GetAsync(owner.TenantId, id, Ct))!.UpcomingClosures);
    }

    [Fact]
    public async Task Another_business_cannot_read_or_change_resources()
    {
        var (victim, attacker) = await TwoOwnersAsync();
        using var scope = Services.CreateScope();
        var resources = Get<IResourceRepository>(scope);
        var victimType = await resources.CreateTypeAsync(ActorOf(victim), "Room", "Room", false, 1, Ct);
        var victimResource = await resources.CreateAsync(ActorOf(victim), new ResourceInput(victimType, null, "Room 1", 1, "teal", true, 0), Ct);
        var closure = await resources.AddClosureAsync(ActorOf(victim), victimResource, new DateTime(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2099, 1, 2, 0, 0, 0, DateTimeKind.Utc), null, Ct);
        var victimLocation = await Get<ILocationRepository>(scope).CreateAsync(ActorOf(victim), new LocationInput("V", "Europe/London", null, 0, null), Ct);
        var rowVersion = (await resources.GetAsync(victim.TenantId, victimResource, Ct))!.Resource.RowVersion;
        var attackerType = await resources.CreateTypeAsync(ActorOf(attacker), "Room", "Room", false, 1, Ct);

        Assert.Null(await resources.GetAsync(attacker.TenantId, victimResource, Ct));
        Assert.DoesNotContain(await resources.ListTypesAsync(attacker.TenantId, Ct), t => t.ResourceTypeId == victimType);
        await Assert.ThrowsAsync<NotFoundException>(() => resources.UpdateAsync(ActorOf(attacker), victimResource, rowVersion,
            new ResourceInput(attackerType, null, "Pwned", 1, "teal", true, 0), Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => resources.ReplaceAvailabilityAsync(ActorOf(attacker), victimResource, [], Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => resources.RemoveClosureAsync(ActorOf(attacker), closure, Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => resources.CreateAsync(ActorOf(attacker), new ResourceInput(victimType, null, "X", 1, "teal", true, 0), Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => resources.CreateAsync(ActorOf(attacker), new ResourceInput(attackerType, victimLocation, "X", 1, "teal", true, 0), Ct));
        await Assert.ThrowsAsync<TenantAccessDeniedException>(() =>
            resources.CreateTypeAsync(new Actor(victim.TenantId, attacker.UserId), "Planted", "Planted", false, 1, Ct));
    }

    // ------------------------------------------------------------------ Customers

    [Fact]
    public async Task Customers_can_be_searched_created_and_updated_with_contacts_notes_recipients_and_history()
    {
        var owner = await TestData.CreateOwnerAsync(Services, "Customer Owner");
        using var scope = Services.CreateScope();
        var actor = ActorOf(owner);
        var customers = Get<ICustomerRepository>(scope);

        var id = await customers.CreateAsync(actor, new CustomerInput("Jane Doe", "Jane", "Doe", "jane@example.test", "07700 900000", "fr-FR",
            false, true, new PostalAddress("2 Mill Lane", null, "Leeds", null, "LS1 1AA", "GB")), Ct);
        await customers.CreateAsync(actor, new CustomerInput("John 100%_Smith", null, null, null, null, null, true, true, null), Ct);
        var contactId = await customers.AddContactAsync(actor, id, ContactKind.Mobile, "Work", "07700 900001", Ct);
        await customers.AddNoteAsync(actor, id, "Prefers mornings", false, Ct);
        await customers.AddNoteAsync(actor, id, "Medical detail", true, Ct);
        var recipientId = await customers.CreateRecipientAsync(actor, id, "Student", "Tom Doe", Ct);

        var page = await customers.SearchAsync(owner.TenantId, "doe", false, 1, 10, Ct);
        Assert.Equal(1, page.TotalCount);
        Assert.Equal(id, Assert.Single(page.Items).CustomerId);
        Assert.Equal("John 100%_Smith", Assert.Single((await customers.SearchAsync(owner.TenantId, "100%_", false, 1, 10, Ct)).Items).DisplayName);
        Assert.Empty((await customers.SearchAsync(owner.TenantId, "0%_S_", false, 1, 10, Ct)).Items); // wildcards are literal
        Assert.Equal(2, (await customers.SearchAsync(owner.TenantId, null, false, 1, 1, Ct)).TotalCount);

        var details = (await customers.GetAsync(owner.TenantId, id, includeConfidentialNotes: false, Ct))!;
        Assert.Equal(("fr-FR", false, true), (details.Customer.PreferredCulture, details.Customer.SmsReminders, details.Customer.EmailReminders));
        Assert.Equal("Leeds", details.Customer.Address!.City);
        Assert.Equal(contactId, Assert.Single(details.Contacts).CustomerContactId);
        Assert.Equal("Prefers mornings", Assert.Single(details.Notes).Body);
        Assert.Equal(2, (await customers.GetAsync(owner.TenantId, id, includeConfidentialNotes: true, Ct))!.Notes.Count);
        Assert.Equal(recipientId, Assert.Single(details.Recipients).ServiceRecipientId);

        await customers.UpdateAsync(actor, id, details.Customer.RowVersion,
            new CustomerInput("Jane Smith", "Jane", "Smith", null, null, null, true, false, null), Ct);
        await customers.UpdateRecipientAsync(actor, recipientId, details.Recipients[0].RowVersion, "Tommy Doe", true, Ct);
        await customers.SetArchivedAsync(actor, id, true, Ct);
        await customers.RemoveContactAsync(actor, contactId, Ct);

        var after = (await customers.GetAsync(owner.TenantId, id, false, Ct))!;
        Assert.Equal(("Jane Smith", true, null), (after.Customer.DisplayName, after.Customer.IsArchived, after.Customer.Address));
        Assert.Empty(after.Contacts);
        Assert.True(Assert.Single(after.Recipients).IsArchived);
        Assert.Empty((await customers.SearchAsync(owner.TenantId, "Jane", false, 1, 10, Ct)).Items);
        Assert.Single((await customers.SearchAsync(owner.TenantId, "Jane", true, 1, 10, Ct)).Items);

        var history = await customers.HistoryAsync(owner.TenantId, id, cancellationToken: Ct);
        Assert.Equal(["Customer.Archived", "Customer.Updated", "Customer.Created"], history.Select(h => h.Action).ToArray());
        Assert.All(history, h => Assert.Equal("Customer Owner owner", h.ActorName));
    }

    [Fact]
    public async Task Another_business_cannot_find_read_or_change_customers()
    {
        var (victim, attacker) = await TwoOwnersAsync();
        using var scope = Services.CreateScope();
        var customers = Get<ICustomerRepository>(scope);
        var victimCustomer = await customers.CreateAsync(ActorOf(victim), new CustomerInput("Secret Person", null, null, "secret@example.test", null, null, true, true, null), Ct);
        var contact = await customers.AddContactAsync(ActorOf(victim), victimCustomer, ContactKind.Email, null, "other@example.test", Ct);
        var note = await customers.AddNoteAsync(ActorOf(victim), victimCustomer, "Private", true, Ct);
        var recipient = await customers.CreateRecipientAsync(ActorOf(victim), victimCustomer, "Student", "Child", Ct);
        var victimDetails = (await customers.GetAsync(victim.TenantId, victimCustomer, true, Ct))!;

        Assert.Empty((await customers.SearchAsync(attacker.TenantId, "Secret", true, 1, 50, Ct)).Items);
        Assert.Null(await customers.GetAsync(attacker.TenantId, victimCustomer, true, Ct));
        Assert.Empty(await customers.HistoryAsync(attacker.TenantId, victimCustomer, cancellationToken: Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => customers.UpdateAsync(ActorOf(attacker), victimCustomer, victimDetails.Customer.RowVersion,
            new CustomerInput("Pwned", null, null, null, null, null, true, true, null), Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => customers.SetArchivedAsync(ActorOf(attacker), victimCustomer, true, Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => customers.AddContactAsync(ActorOf(attacker), victimCustomer, ContactKind.Phone, null, "1", Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => customers.RemoveContactAsync(ActorOf(attacker), contact, Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => customers.AddNoteAsync(ActorOf(attacker), victimCustomer, "x", false, Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => customers.RemoveNoteAsync(ActorOf(attacker), note, Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => customers.CreateRecipientAsync(ActorOf(attacker), victimCustomer, "Student", "x", Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => customers.UpdateRecipientAsync(ActorOf(attacker), recipient, victimDetails.Recipients[0].RowVersion, "x", false, Ct));
        await Assert.ThrowsAsync<TenantAccessDeniedException>(() => customers.SetArchivedAsync(new Actor(victim.TenantId, attacker.UserId), victimCustomer, true, Ct));

        var unchanged = (await customers.GetAsync(victim.TenantId, victimCustomer, true, Ct))!;
        Assert.Equal(("Secret Person", false, 1, 1), (unchanged.Customer.DisplayName, unchanged.Customer.IsArchived, unchanged.Contacts.Count, unchanged.Notes.Count));
    }

    // ------------------------------------------------------------------ Onboarding and templates

    [Fact]
    public async Task Onboarding_step_only_moves_forward_and_counts_records()
    {
        var owner = await TestData.CreateOwnerAsync(Services, "Onboarding Owner");
        using var scope = Services.CreateScope();
        var onboarding = Get<IOnboardingRepository>(scope);

        await onboarding.SetStepAsync(ActorOf(owner), 5, Ct);
        await onboarding.SetStepAsync(ActorOf(owner), 4, Ct);
        await Get<ILocationRepository>(scope).CreateAsync(ActorOf(owner), new LocationInput("Main", "Europe/London", null, 0, null), Ct);

        var state = (await onboarding.GetAsync(owner.TenantId, Ct))!;
        Assert.Equal((5, 1, 0), (state.Step, state.LocationCount, state.StaffCount));

        var stranger = await TestData.CreateOwnerAsync(Services, "Stranger");
        await Assert.ThrowsAsync<TenantAccessDeniedException>(() => onboarding.SetStepAsync(new Actor(owner.TenantId, stranger.UserId), 9, Ct));
    }

    [Fact]
    public async Task A_salon_and_a_driving_instructor_get_different_management_features_from_the_same_code()
    {
        var salon = await TestData.CreateOwnerAsync(Services, "Salon Features");
        var driving = await TestData.CreateOwnerAsync(Services, "Driving Features");
        using var scope = Services.CreateScope();
        await ApplyAsync(scope, salon, "Hairdressers");
        await ApplyAsync(scope, driving, "DrivingInstructors");
        var resolver = Get<ConfigurationResolver>(scope);

        var salonFeatures = ManagementFeatures.From((await resolver.ResolveAsync(salon.TenantId, Ct))!);
        var drivingFeatures = ManagementFeatures.From((await resolver.ResolveAsync(driving.TenantId, Ct))!);

        Assert.True(salonFeatures.UsesBuffers);
        Assert.Equal(5, salonFeatures.DefaultCleanupMinutes);
        Assert.False(salonFeatures.UsesServiceRecipients);
        Assert.False(drivingFeatures.UsesBuffers);
        Assert.True(drivingFeatures.UsesServiceRecipients);
        Assert.True(drivingFeatures.UsesCustomerPremises);
        Assert.Equal("Student", drivingFeatures.RecipientTypeKey);
        Assert.Contains("Service.BuffersNotAvailable", drivingFeatures.Validate(SimpleService("Lesson") with { CleanupMinutes = 5 }));
        Assert.Empty(salonFeatures.Validate(SimpleService("Cut") with { CleanupMinutes = 5 }));
    }

    private async Task<(TestOwner Victim, TestOwner Attacker)> TwoOwnersAsync() =>
        (await TestData.CreateOwnerAsync(Services, "Victim Business"), await TestData.CreateOwnerAsync(Services, "Attacker Business"));

    private static ServiceInput SimpleService(string name) =>
        new(null, name, null, 30, PricingMode.Fixed, 25m, 0, 0, 1, "blue", true, 0, [new ServiceRequirement(RequirementKind.Staff, null, 1)]);

    private static async Task ApplyAsync(IServiceScope scope, TestOwner owner, string industryCode)
    {
        var industries = await Get<IReferenceDataRepository>(scope).ListIndustriesAsync(Ct);
        var industryId = industries.Single(i => i.Code == industryCode).IndustryId;
        await Get<TenantConfigurationService>(scope).ApplyIndustryAsync(owner.TenantId, owner.UserId, industryId, Ct);
    }
}
