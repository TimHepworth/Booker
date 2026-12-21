using System.Globalization;
using System.Text.RegularExpressions;
using Booker.Application.Booking;
using Booker.Application.Configuration;
using Booker.IntegrationTests;
using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Booker.EndToEndTests;

/// <summary>
/// Phase 5 acceptance in a real browser: create, move, resize and cancel in the diary in both themes and both
/// languages; a refused drag puts the appointment back with a localised reason; the phone layout is an agenda with a
/// form instead of dragging; another template draws resource columns with the same code; no serious axe findings.
/// </summary>
public sealed class Phase5DiaryTests(BrowserFixture app)
{
    private const double PxPerMinute = 1.1;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("light", "en-GB")]
    [InlineData("dark", "fr-FR")]
    public async Task Owner_creates_moves_resizes_and_cancels_in_the_diary(string theme, string culture)
    {
        var world = await BookingWorld.CreateAsync(app.Services, "Diary " + theme, Ct);
        using (var setup = app.Services.CreateScope())
        {
            await setup.ServiceProvider.GetRequiredService<TenantConfigurationService>().ApplyIndustryAsync(world.Owner.TenantId, world.Owner.UserId, 101, Ct);
        }

        var anna = await world.StaffAsync("Anna", Ct);
        var ben = await world.StaffAsync("Ben", Ct);
        var cut = await world.ServiceAsync("Cut", 60, Ct, staffIds: [anna, ben]);
        var alice = await world.CustomerAsync("Alice Ashdown", Ct);
        var bob = await world.CustomerAsync("Bob Barton", Ct);
        await world.CustomerAsync("Cara Cole", Ct);
        long aliceId;
        using (var scope = app.Services.CreateScope())
        {
            var engine = BookingWorld.Engine(scope);
            aliceId = (await engine.CreateAsync(world.Request(BookingWorld.At(10), cut, alice, r => r with { StaffIds = [anna] }), Ct)).AppointmentId;
            await engine.CreateAsync(world.Request(BookingWorld.At(12), cut, bob, r => r with { StaffIds = [anna] }), Ct);
        }

        var page = await app.NewPageAsync(theme);
        await page.SetViewportSizeAsync(1280, 900);
        await LogInAsync(page, world.Owner.Email);
        if (culture == "fr-FR")
        {
            await page.Locator("button[aria-label] .bi-translate").ClickAsync();
            await page.Locator("button[lang=fr-FR]").ClickAsync();
            await Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "fr-FR");
        }

        await Expect(page.Locator("html")).ToHaveAttributeAsync("data-bs-theme", theme);
        await page.GotoAsync("/app/diary?view=Day&date=2030-06-03");
        var annaColumn = page.Locator($"[data-kb-col='s{anna}']");
        var benColumn = page.Locator($"[data-kb-col='s{ben}']");
        await Expect(annaColumn).ToBeVisibleAsync();
        await Expect(page.Locator(".kb-diary-colhead")).ToHaveTextAsync(["Anna", "Ben"]);
        var aliceBlock = page.Locator($"[data-kb-appt='{aliceId}']");
        await Expect(aliceBlock).ToContainTextAsync("Alice Ashdown");
        await Expect(aliceBlock.Locator(".kb-appt-time")).ToContainTextAsync("10:00");
        await ScrollToAsync(page, 9 * 60);

        // Drag 10:00 → 13:00.
        await DragAsync(page, aliceBlock, 0, 180 * PxPerMinute);
        await Expect(aliceBlock.Locator(".kb-appt-time")).ToContainTextAsync("13:00");
        await Expect(aliceBlock).Not.ToHaveClassAsync(new Regex("kb-appt-saving"));
        Assert.Equal(BookingWorld.At(13), (await GetAsync(world, aliceId)).Appointment.StartUtc);

        // Resize to 90 minutes from the bottom edge.
        await ScrollToAsync(page, 11 * 60);
        await DragAsync(page, aliceBlock.Locator(".kb-appt-resize"), 0, 30 * PxPerMinute);
        await Expect(aliceBlock.Locator(".kb-appt-time")).ToContainTextAsync("14:30");
        Assert.Equal(BookingWorld.At(14, 30), (await GetAsync(world, aliceId)).Appointment.EndUtc);

        // Onto Bob at 12:00: refused, put back, and the reason is shown in the page language.
        var before = await aliceBlock.BoundingBoxAsync();
        await DragAsync(page, aliceBlock, 0, -60 * PxPerMinute);
        var toast = page.Locator(".toast-container[data-kb-js] .toast-body").Last;
        await Expect(toast).ToContainTextAsync(culture == "fr-FR" ? "Coiffeur : indisponible à cet horaire" : "Stylist: not available at that time");
        await Expect(aliceBlock.Locator(".kb-appt-time")).ToContainTextAsync("13:00");
        var after = await aliceBlock.BoundingBoxAsync();
        Assert.Equal(before!.Y, after!.Y, 1.0);
        Assert.Equal(BookingWorld.At(13), (await GetAsync(world, aliceId)).Appointment.StartUtc);

        // Across to Ben's column.
        var annaBox = await annaColumn.BoundingBoxAsync();
        var benBox = await benColumn.BoundingBoxAsync();
        await DragAsync(page, aliceBlock, benBox!.X - annaBox!.X, 0);
        await Expect(benColumn.Locator($"[data-kb-appt='{aliceId}']")).ToBeVisibleAsync();
        Assert.Equal(ben, (await GetAsync(world, aliceId)).Staff.Single(s => s.IsActive).OwnerId);

        // Click an empty slot in Anna's column at 15:00 to book Cara.
        await ScrollToAsync(page, 14 * 60);
        var from = int.Parse(await annaColumn.GetAttributeAsync("data-kb-from") ?? "0", CultureInfo.InvariantCulture);
        annaBox = await annaColumn.BoundingBoxAsync();
        await page.Mouse.ClickAsync(annaBox!.X + (annaBox.Width / 2), (float)(annaBox.Y + (((15 * 60) - from) * PxPerMinute) + 5));
        var editor = page.Locator("[data-kb-diary-editor]");
        await Expect(editor).ToBeVisibleAsync();
        await Expect(editor.Locator("[name=Time]")).ToHaveValueAsync("15:00");
        await Expect(editor.Locator("[name=StaffId]")).ToHaveValueAsync(anna.ToString(CultureInfo.InvariantCulture));
        await editor.Locator("[data-kb-customer-search]").FillAsync("Cara");
        await editor.Locator("[data-kb-customer]").First.ClickAsync();
        await Expect(editor.Locator("[data-kb-customer-chosen]")).ToHaveTextAsync("Cara Cole");
        await editor.Locator("[name=ServiceId]").SelectOptionAsync(cut.ToString(CultureInfo.InvariantCulture));
        await editor.Locator("[data-kb-editor-save]").ClickAsync();
        await Expect(editor).ToBeHiddenAsync();
        var caraBlock = annaColumn.Locator(".kb-appt", new() { HasText = "Cara Cole" });
        await Expect(caraBlock.Locator(".kb-appt-time")).ToContainTextAsync("15:00");

        await AssertAccessibleAsync(page);

        // Open it and cancel it: it leaves the diary.
        await caraBlock.ClickAsync();
        await Expect(editor).ToBeVisibleAsync();
        await Expect(editor.Locator("[data-kb-customer-chosen]")).ToHaveTextAsync("Cara Cole");
        await editor.Locator("[data-kb-editor-cancel]").ClickAsync();
        await editor.Locator("[data-kb-editor-confirm-yes]").ClickAsync();
        await Expect(editor).ToBeHiddenAsync();
        await Expect(caraBlock).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Keyboard_moves_and_the_week_and_month_views_work_without_a_mouse()
    {
        var world = await BookingWorld.CreateAsync(app.Services, "Diary Keyboard", Ct);
        var anna = await world.StaffAsync("Anna", Ct);
        var cut = await world.ServiceAsync("Cut", 30, Ct, staffIds: [anna]);
        var alice = await world.CustomerAsync("Alice Keys", Ct);
        long id;
        using (var scope = app.Services.CreateScope())
        {
            id = (await BookingWorld.Engine(scope).CreateAsync(world.Request(BookingWorld.At(10), cut, alice), Ct)).AppointmentId;
        }

        var page = await app.NewPageAsync();
        await LogInAsync(page, world.Owner.Email);
        await page.GotoAsync("/app/diary?view=Day&date=2030-06-03");
        var block = page.Locator($"[data-kb-appt='{id}']");
        await block.FocusAsync();
        await page.Keyboard.PressAsync("Alt+ArrowDown");
        await Expect(block.Locator(".kb-appt-time")).ToContainTextAsync("10:15");
        await Expect(block).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Alt+Shift+ArrowDown");
        await Expect(block.Locator(".kb-appt-time")).ToContainTextAsync("11:00");
        Assert.Equal(BookingWorld.At(11), (await GetAsync(world, id)).Appointment.EndUtc);
        await Expect(page.Locator("[data-kb-diary-live]")).ToHaveTextAsync("Moved.");

        await page.Locator("[data-kb-diary-view=Week]").ClickAsync();
        await Expect(page.Locator(".kb-diary-colhead")).ToHaveCountAsync(7);
        await Expect(page.Locator($"[data-kb-col='2030-06-03'] [data-kb-appt='{id}']")).ToBeVisibleAsync();
        await page.Locator($"[data-kb-appt='{id}']").FocusAsync();
        await page.Keyboard.PressAsync("Alt+ArrowRight");
        await Expect(page.Locator($"[data-kb-col='2030-06-04'] [data-kb-appt='{id}']")).ToBeVisibleAsync();

        await page.Locator("[data-kb-diary-view=Month]").ClickAsync();
        await Expect(page.Locator($".kb-diary-month [data-kb-appt='{id}']")).ToBeVisibleAsync();
        await page.Locator("[data-kb-diary-nav=next]").ClickAsync();
        await Expect(page.Locator("[data-kb-diary-title]")).ToContainTextAsync("July 2030");
        await page.Locator("[data-kb-diary-nav=prev]").ClickAsync();
        await page.Locator(".kb-month-date[data-kb-diary-goto='2030-06-04']").ClickAsync();
        await Expect(page.Locator("[data-kb-diary-view=Day]")).ToHaveAttributeAsync("aria-pressed", "true");
        await Expect(page.Locator($"[data-kb-appt='{id}']")).ToBeVisibleAsync();

        await AssertAccessibleAsync(page);
    }

    [Fact]
    public async Task On_a_phone_the_diary_is_an_agenda_and_the_editor_replaces_dragging()
    {
        var world = await BookingWorld.CreateAsync(app.Services, "Diary Phone", Ct);
        using (var setup = app.Services.CreateScope())
        {
            await setup.ServiceProvider.GetRequiredService<TenantConfigurationService>().ApplyIndustryAsync(world.Owner.TenantId, world.Owner.UserId, 101, Ct);
        }

        var anna = await world.StaffAsync("Anna", Ct);
        var cut = await world.ServiceAsync("Cut", 30, Ct, staffIds: [anna]);
        var alice = await world.CustomerAsync("Alice Phone", Ct);
        long id;
        using (var scope = app.Services.CreateScope())
        {
            id = (await BookingWorld.Engine(scope).CreateAsync(world.Request(BookingWorld.At(10), cut, alice), Ct)).AppointmentId;
        }

        var page = await app.NewPageAsync("dark");
        await page.SetViewportSizeAsync(375, 740);
        await LogInAsync(page, world.Owner.Email);
        await page.Locator("button[aria-label] .bi-translate").ClickAsync();
        await page.Locator("button[lang=fr-FR]").ClickAsync();
        await Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "fr-FR");
        await page.GotoAsync("/app/diary?date=2030-06-03");

        var item = page.Locator($".kb-agenda [data-kb-appt='{id}']");
        await Expect(item).ToBeVisibleAsync();
        var box = await item.BoundingBoxAsync();
        Assert.True(box!.Height >= 44, "Touch targets are at least 44px tall.");
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= window.innerWidth + 1"), "The diary fits the phone.");

        await item.ClickAsync();
        var editor = page.Locator("[data-kb-diary-editor]");
        await Expect(editor).ToBeVisibleAsync();
        await editor.Locator("[name=Time]").FillAsync("11:30");
        await editor.Locator("[data-kb-editor-save]").ClickAsync();
        await Expect(editor).ToBeHiddenAsync();
        await Expect(item).ToContainTextAsync("11:30");
        Assert.Equal(BookingWorld.At(11, 30), (await GetAsync(world, id)).Appointment.StartUtc);
    }

    [Fact]
    public async Task A_resource_template_draws_room_columns_with_the_same_diary()
    {
        var world = await BookingWorld.CreateAsync(app.Services, "Diary Rooms", Ct);
        await StudioTemplate.ApplyAsync(app.OpenAdminAsync, app.Services, world.Owner.TenantId, world.Owner.UserId, Ct);
        int roomType;
        using (var scope = app.Services.CreateScope())
        {
            // Applying the template created its resource type.
            roomType = (await scope.ServiceProvider.GetRequiredService<Application.Management.IResourceRepository>().ListTypesAsync(world.Owner.TenantId, Ct))
                .Single(t => t.TypeKey == "RehearsalRoom").ResourceTypeId;
        }

        var roomA = await world.ResourceAsync(roomType, "Room A", 5, Ct);
        await world.ResourceAsync(roomType, "Room B", 5, Ct);
        var hire = await world.ServiceAsync("Room hire", 120, Ct, price: 20m, mode: Domain.Configuration.PricingMode.PerHour, cleanup: 15,
            requirements: [new Application.Management.ServiceRequirement(Domain.Configuration.RequirementKind.Resource, roomType, 1)]);
        var band = await world.CustomerAsync("The Loud Band", Ct);
        long id;
        using (var scope = app.Services.CreateScope())
        {
            // The template asks how many musicians are coming.
            var musicians = (await scope.ServiceProvider.GetRequiredService<ICustomFieldRepository>().ListAsync(world.Owner.TenantId, Domain.Configuration.FieldEntity.Appointment, Ct))
                .Single(f => f.FieldKey == "Musicians");
            id = (await BookingWorld.Engine(scope).CreateAsync(world.Request(BookingWorld.At(18), hire, band, r => r with
            {
                ResourceIds = [roomA],
                FieldValues = [new CustomFieldValue(musicians.CustomFieldDefinitionId, Number: 4)],
            }), Ct)).AppointmentId;
        }

        var page = await app.NewPageAsync();
        await page.SetViewportSizeAsync(1280, 900);
        await LogInAsync(page, world.Owner.Email);
        await page.GotoAsync("/app/diary?view=Day&date=2030-06-03");

        await Expect(page.Locator(".kb-diary-colhead")).ToHaveTextAsync(["Room A", "Room B"]);
        await Expect(page.Locator("[data-kb-diary-columns=Resource]")).ToHaveTextAsync("Rooms");
        await Expect(page.Locator("[data-kb-nav=diary]")).ToBeVisibleAsync();
        await Expect(page.Locator($"[data-kb-col='r{roomA}'] [data-kb-appt='{id}']")).ToContainTextAsync("The Loud Band");
        await Expect(page.Locator($"[data-kb-col='r{roomA}'] .kb-diary-buffer")).ToHaveCountAsync(1);
        await Expect(page.Locator("[data-kb-diary-new]")).ToContainTextAsync("Session");

        await page.Locator("[data-kb-diary-new]").ClickAsync();
        var editor = page.Locator("[data-kb-diary-editor]");
        await Expect(editor.Locator("[name=ResourceId]")).ToBeVisibleAsync();
        await Expect(editor.Locator("[name=Duration]")).ToBeVisibleAsync();
        await Expect(editor.Locator("[data-kb-field=BandName]")).ToBeVisibleAsync();
        await Expect(editor.Locator("label[for=kb-editor-customer]")).ToHaveTextAsync("Musician");
    }

    // ------------------------------------------------------------------ Helpers

    private async Task<AppointmentDetails> GetAsync(BookingWorld world, long id)
    {
        using var scope = app.Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<IAppointmentRepository>().GetAsync(world.Owner.TenantId, id, Ct))!;
    }

    private static async Task ScrollToAsync(IPage page, int minute) =>
        await page.EvaluateAsync(
            "m => { const s = document.querySelector('.kb-diary-scroll'); const c = document.querySelector('[data-kb-from]'); s.scrollTop = (m - Number(c.dataset.kbFrom)) * 1.1; }",
            minute);

    private static async Task DragAsync(IPage page, ILocator handle, double dx, double dy)
    {
        var box = await handle.BoundingBoxAsync();
        var x = box!.X + (box.Width / 2);
        var y = box.Y + Math.Min(box.Height / 2, 6f);
        await page.Mouse.MoveAsync(x, y);
        await page.Mouse.DownAsync();
        await page.Mouse.MoveAsync((float)(x + (dx / 2)), (float)(y + (dy / 2)), new() { Steps = 5 });
        await page.Mouse.MoveAsync((float)(x + dx), (float)(y + dy), new() { Steps = 5 });

        // Every drag in these tests ends in a move request; wait for the server's answer and the redraw after it.
        await page.RunAndWaitForResponseAsync(() => page.Mouse.UpAsync(), r => r.Url.Contains("/move", StringComparison.Ordinal));
        await Expect(page.Locator(".kb-appt-saving")).ToHaveCountAsync(0);
    }

    private static async Task AssertAccessibleAsync(IPage page)
    {
        var results = await page.RunAxe(new AxeRunOptions { RunOnly = new RunOnlyOptions { Type = "tag", Values = ["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa"] } });
        var serious = results.Violations.Where(v => v.Impact is "serious" or "critical").ToList();
        Assert.True(serious.Count == 0, string.Join('\n', serious.Select(v => $"{v.Id}: {v.Help} — {string.Join(", ", v.Nodes.Take(3).Select(n => n.Html))}")));
    }

    private static async Task LogInAsync(IPage page, string email)
    {
        await page.GotoAsync("/login");
        await page.Locator("#Email").FillAsync(email);
        await page.Locator("#Password").FillAsync(TestData.Password);
        await page.Locator("form[action='/login'] button[type=submit]").ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/app$"));
    }
}
