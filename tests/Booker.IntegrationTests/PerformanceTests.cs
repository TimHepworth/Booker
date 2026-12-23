using System.Diagnostics;
using System.Globalization;
using System.Net;
using Booker.Application.Booking;
using Booker.Application.Management;
using Booker.Domain.Exceptions;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>
/// Phase 15 SQL performance review with realistic volumes: a busy business with two years of diary (six staff,
/// eight appointments each a day, 35,040 appointments) and 20,000 customers, next to a neighbour business of
/// about 12,000 appointments. The pages and services that read the most are timed through the real application and
/// must stay well inside generous limits, which would only be broken by a scan of the whole table. The timings are
/// written to the test output and to <c>booker-performance.txt</c> in the temp folder, for TEST_RESULTS.
/// </summary>
public sealed class PerformanceTests(SqlServerFixture sql)
{
    private const int Runs = 5;

    /// <summary>The median a page or service call may take. Local runs take a small fraction of this.</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(2);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IServiceProvider Services => sql.Web.Services;

    [Fact]
    public async Task Busy_diary_dashboard_customer_search_and_availability_stay_fast_with_realistic_volumes()
    {
        var neighbour = await BookingWorld.CreateAsync(Services, "Volume Neighbour", Ct);
        var neighbourStaff = new List<int>();
        for (var i = 0; i < 4; i++)
        {
            neighbourStaff.Add(await neighbour.StaffAsync("Neighbour " + i, Ct));
        }

        var neighbourService = await neighbour.ServiceAsync("Cut", 60, Ct, staffIds: neighbourStaff);
        await SeedAsync(neighbour, neighbourService, days: 365, customers: 10_000);

        var world = await BookingWorld.CreateAsync(Services, "Volume Salon", Ct);
        var staff = new List<int>();
        for (var i = 0; i < 6; i++)
        {
            staff.Add(await world.StaffAsync("Stylist " + i, Ct));
        }

        var service = await world.ServiceAsync("Cut", 60, Ct, staffIds: staff);
        var seeded = await SeedAsync(world, service, days: 730, customers: 20_000);
        Assert.True(seeded >= 35_000, $"Only {seeded} appointments were seeded.");

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var day = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var results = new List<(string Name, TimeSpan Median)>();

        using var client = new WebClient(sql.Web);
        Assert.Equal(HttpStatusCode.Redirect, (await client.LoginAsync(world.Owner.Email, world.Owner.Password)).StatusCode);

        async Task PageAsync(string name, string path, string expected)
        {
            var html = await client.GetHtmlAsync(path);
            Assert.Contains(expected, html, StringComparison.Ordinal);
            results.Add((name, await MedianAsync(() => client.GetHtmlAsync(path))));
        }

        await PageAsync("Dashboard", "/app", "Volume Customer");
        await PageAsync("Diary page", "/app/diary", "data-kb-diary");
        await PageAsync("Diary feed, one day", $"/app/diary/feed?start={day}&days=1", "Volume Customer");
        await PageAsync("Diary feed, one week", $"/app/diary/feed?start={monday}&days=7", "Volume Customer");
        await PageAsync("Diary feed, six weeks", $"/app/diary/feed?start={monday}&days=42", "Volume Customer");
        await PageAsync("Customer list, first page", "/app/customers", "Volume Customer");
        await PageAsync("Customer list, page 200", "/app/customers?page=200", "Volume Customer");
        await PageAsync("Customer search by name", "/app/customers?q=Customer%2012345", "Volume Customer 12345");
        await PageAsync("Customer search by email", "/app/customers?q=volume777%40", "volume777@example.test");
        await PageAsync("Diary customer lookup", "/app/diary/customers?q=Volume%20Customer%201999", "Volume Customer 1999");

        var busiest = await ScalarAsync<long>(
            "SELECT TOP (1) CustomerId FROM dbo.KB_AppointmentAttendees WHERE TenantId = @p0 GROUP BY CustomerId ORDER BY COUNT(*) DESC, CustomerId",
            world.Owner.TenantId);
        await PageAsync("Customer with booking history", $"/app/customers/{busiest}", "Volume Customer");

        // The engine's own reads: a week of free times for any stylist, then a booking into one of them.
        var request = world.Request(DateTime.UtcNow, service, 0, r => r with { Attendees = [] });
        IReadOnlyList<AvailableSlot> slots = [];
        results.Add(("Availability, one week, six staff", await MedianAsync(async () =>
        {
            using var scope = Services.CreateScope();
            slots = await BookingWorld.Availability(scope).FindSlotsAsync(request, today.AddDays(1), today.AddDays(7), Ct);
        })));
        Assert.NotEmpty(slots);

        var customer = await world.CustomerAsync("Volume Booker", Ct);
        var booking = Stopwatch.StartNew();
        using (var scope = Services.CreateScope())
        {
            await BookingWorld.Engine(scope).CreateAsync(world.Request(slots[0].StartUtc, service, customer), Ct);
        }

        booking.Stop();
        results.Add(("Booking into a busy calendar", booking.Elapsed));

        var report = string.Join(Environment.NewLine, results.Select(r => $"{r.Name,-36} {r.Median.TotalMilliseconds,8:0.0} ms"));
        TestContext.Current.TestOutputHelper?.WriteLine(report);
        await File.WriteAllTextAsync(Path.Combine(Path.GetTempPath(), "booker-performance.txt"),
            $"{seeded} appointments for the busy business; median of {Runs} after a warm-up{Environment.NewLine}{report}{Environment.NewLine}", Ct);
        Assert.All(results, r => Assert.True(r.Median < Limit, $"{r.Name} took {r.Median.TotalMilliseconds:0} ms."));
    }

    private static async Task<TimeSpan> MedianAsync(Func<Task> action)
    {
        var times = new List<TimeSpan>();
        for (var i = 0; i < Runs; i++)
        {
            var watch = Stopwatch.StartNew();
            await action();
            times.Add(watch.Elapsed);
        }

        return times.Order().ElementAt(Runs / 2);
    }

    /// <summary>
    /// Test-only bulk seed through the admin connection: customers, then <paramref name="days"/> days centred on today
    /// with each stylist booked from 09:00 to 17:00 UTC; one in ten cancelled, past ones completed, some pending.
    /// </summary>
    private async Task<int> SeedAsync(BookingWorld world, int serviceId, int days, int customers)
    {
        const string Seed = """
            SET NOCOUNT ON;
            SET XACT_ABORT ON;
            DECLARE @t INT = @p0, @loc INT = @p1, @svc INT = @p2, @user BIGINT = @p3, @days INT = @p4, @customers INT = @p5;
            DECLARE @today DATE = CAST(SYSUTCDATETIME() AS DATE);

            -- Bookings made by other tests at the same time insert an appointment and then its child rows; the seed
            -- takes every table it writes up front, in that same order, so it makes them wait instead of deadlocking.
            DECLARE @locked INT;
            BEGIN TRAN;
            SELECT @locked = COUNT(*) FROM dbo.KB_Customers WITH (TABLOCKX, HOLDLOCK);
            SELECT @locked = COUNT(*) FROM dbo.KB_Appointments WITH (TABLOCKX, HOLDLOCK);
            SELECT @locked = COUNT(*) FROM dbo.KB_AppointmentServices WITH (TABLOCKX, HOLDLOCK);
            SELECT @locked = COUNT(*) FROM dbo.KB_AppointmentStaff WITH (TABLOCKX, HOLDLOCK);
            SELECT @locked = COUNT(*) FROM dbo.KB_AppointmentAttendees WITH (TABLOCKX, HOLDLOCK);
            SELECT @locked = COUNT(*) FROM dbo.KB_AppointmentStatusHistory WITH (TABLOCKX, HOLDLOCK);

            WITH n AS (SELECT TOP (@customers) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS i FROM sys.all_objects AS a CROSS JOIN sys.all_objects AS b)
            INSERT dbo.KB_Customers (TenantId, DisplayName, Email, Phone)
            SELECT @t, CONCAT(N'Volume Customer ', i), CONCAT(N'volume', i, N'@example.test'), CONCAT(N'+447700', RIGHT(CONCAT('000000', i), 6)) FROM n;

            SELECT ROW_NUMBER() OVER (ORDER BY StaffId) - 1 AS k, StaffId INTO #staff FROM dbo.KB_Staff WHERE TenantId = @t;
            SELECT ROW_NUMBER() OVER (ORDER BY CustomerId) - 1 AS k, CustomerId INTO #cust FROM dbo.KB_Customers WHERE TenantId = @t;
            DECLARE @staffCount INT = (SELECT COUNT(*) FROM #staff), @custCount INT = (SELECT COUNT(*) FROM #cust);

            WITH n AS (SELECT TOP (@days * @staffCount * 8) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) - 1 AS i
                         FROM sys.all_objects AS a CROSS JOIN sys.all_objects AS b)
            SELECT i, DATEADD(DAY, i / (@staffCount * 8) - @days / 2, @today) AS d, (i / 8) % @staffCount AS sk, 9 + i % 8 AS h
              INTO #plan FROM n;

            INSERT dbo.KB_Appointments (TenantId, BookingReference, LocationId, StartUtc, EndUtc, TimeZoneId, StatusCode, Capacity,
                                        PriceAmount, CurrencyCode, Source, CreatedByUserId)
            SELECT @t, CONCAT('V', i), @loc, DATEADD(HOUR, h, CAST(d AS DATETIME2 (0))), DATEADD(HOUR, h + 1, CAST(d AS DATETIME2 (0))), 'Europe/London',
                   CASE WHEN i % 10 = 3 THEN 'Cancelled' WHEN d < @today THEN 'Completed' WHEN i % 17 = 5 THEN 'Pending' ELSE 'Confirmed' END,
                   1, 40, 'GBP', 'Staff', @user
              FROM #plan;

            SELECT p.i, p.sk, a.AppointmentId, a.StartUtc, a.EndUtc, a.StatusCode
              INTO #made
              FROM #plan AS p JOIN dbo.KB_Appointments AS a ON a.TenantId = @t AND a.BookingReference = CONCAT('V', p.i);

            INSERT dbo.KB_AppointmentServices (TenantId, AppointmentId, SequenceNo, ServiceId, ServiceName, StartOffsetMinutes, DurationMinutes,
                                               PreparationMinutes, CleanupMinutes, PricingMode, PriceAmount)
            SELECT @t, AppointmentId, 1, @svc, N'Cut', 0, 60, 0, 0, 'Fixed', 40 FROM #made;

            INSERT dbo.KB_AppointmentStaff (TenantId, AppointmentId, StaffId, SequenceNo, StartUtc, EndUtc, BlockStartUtc, BlockEndUtc, IsActive)
            SELECT @t, m.AppointmentId, s.StaffId, 1, m.StartUtc, m.EndUtc, m.StartUtc, m.EndUtc, CASE WHEN m.StatusCode = 'Cancelled' THEN 0 ELSE 1 END
              FROM #made AS m JOIN #staff AS s ON s.k = m.sk;

            INSERT dbo.KB_AppointmentAttendees (TenantId, AppointmentId, CustomerId, IsPrimary, Places)
            SELECT @t, m.AppointmentId, c.CustomerId, 1, 1 FROM #made AS m JOIN #cust AS c ON c.k = m.i % @custCount;

            INSERT dbo.KB_AppointmentStatusHistory (TenantId, AppointmentId, FromStatusCode, ToStatusCode, ChangedUtc, ChangedByUserId)
            SELECT @t, AppointmentId, NULL, StatusCode, DATEADD(DAY, -3, StartUtc), @user FROM #made;

            COMMIT;
            SELECT COUNT(*) FROM #made;
            """;
        return await ScalarAsync<int>(Seed, world.Owner.TenantId, world.LocationId, serviceId, world.Owner.UserId, days, customers);
    }

    private async Task<T> ScalarAsync<T>(string text, params object[] parameters)
    {
        await using var connection = await sql.OpenAdminAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = text;
        command.CommandTimeout = 300;
        for (var i = 0; i < parameters.Length; i++)
        {
            command.Parameters.Add(new SqlParameter("@p" + i, parameters[i]));
        }

        return (T)(await command.ExecuteScalarAsync(Ct))!;
    }
}

/// <summary>
/// Phase 15 concurrent booking load test: many bookings at once, on the same staff and times, through the engine.
/// Exactly one booking wins each staff member and hour, the database never holds two active allocations that
/// overlap, and the throughput is recorded.
/// </summary>
public sealed class ConcurrentBookingLoadTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IServiceProvider Services => sql.Web.Services;

    [Fact]
    public async Task Hundreds_of_simultaneous_bookings_never_double_book_anyone()
    {
        var world = await BookingWorld.CreateAsync(Services, "Load Salon", Ct);
        var staff = new List<int>();
        for (var i = 0; i < 4; i++)
        {
            staff.Add(await world.StaffAsync("Load " + i, Ct));
        }

        var service = await world.ServiceAsync("Cut", 60, Ct, staffIds: staff);
        var customers = new List<long>();
        for (var i = 0; i < 40; i++)
        {
            customers.Add(await world.CustomerAsync("Load Customer " + i, Ct));
        }

        // Phase 1: three customers race for each stylist at each of eight hours: 96 attempts, 32 places.
        var named = (from hour in Enumerable.Range(9, 8)
                     from member in staff
                     from attempt in Enumerable.Range(0, 3)
                     select (Start: BookingWorld.At(hour), Staff: (int?)member)).ToList();

        // Phase 2: on the next day, eight customers an hour ask for anyone at each of eight hours: 64 attempts, 32 places.
        var anyone = (from hour in Enumerable.Range(9, 8)
                      from attempt in Enumerable.Range(0, 8)
                      select (Start: BookingWorld.At(hour, dayOffset: 1), Staff: (int?)null)).ToList();

        var attempts = named.Concat(anyone).ToList();
        using var gate = new SemaphoreSlim(0);
        var tasks = attempts.Select(async (a, i) =>
        {
            using var scope = Services.CreateScope();
            var engine = BookingWorld.Engine(scope);
            await gate.WaitAsync(Ct);
            try
            {
                await engine.CreateAsync(world.Request(a.Start, service, customers[i % customers.Count],
                    r => a.Staff is { } id ? r with { StaffIds = [id] } : r), Ct);
                return a.Staff is null ? "anyone" : "named";
            }
            catch (BookingConflictException)
            {
                return "conflict";
            }
            catch (DomainValidationException refused) when (refused.ReasonCode is "Booking.StaffUnavailable" or "Booking.NoStaffAvailable")
            {
                return "conflict";
            }
        }).ToList();

        var watch = Stopwatch.StartNew();
        gate.Release(attempts.Count);
        var outcomes = await Task.WhenAll(tasks);
        watch.Stop();

        Assert.Equal(32, outcomes.Count(o => o == "named"));
        var anyoneBooked = outcomes.Count(o => o == "anyone");
        Assert.InRange(anyoneBooked, 8, 32);
        Assert.Equal(attempts.Count, outcomes.Length);

        await using var connection = await sql.OpenAdminAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COUNT(*)
              FROM dbo.KB_AppointmentStaff AS a
              JOIN dbo.KB_AppointmentStaff AS b
                ON b.TenantId = a.TenantId AND b.StaffId = a.StaffId AND b.AppointmentStaffId > a.AppointmentStaffId
               AND b.BlockStartUtc < a.BlockEndUtc AND b.BlockEndUtc > a.BlockStartUtc
             WHERE a.TenantId = @t AND a.IsActive = 1 AND b.IsActive = 1;
            SELECT COUNT(*) FROM dbo.KB_AppointmentStaff WHERE TenantId = @t AND IsActive = 1;
            """;
        command.Parameters.Add(new SqlParameter("@t", world.Owner.TenantId));
        await using var reader = await command.ExecuteReaderAsync(Ct);
        await reader.ReadAsync(Ct);
        Assert.Equal(0, reader.GetInt32(0));
        await reader.NextResultAsync(Ct);
        await reader.ReadAsync(Ct);
        Assert.Equal(32 + anyoneBooked, reader.GetInt32(0));

        var report = $"{attempts.Count} simultaneous attempts, {32 + anyoneBooked} booked, {attempts.Count - 32 - anyoneBooked} refused, "
            + $"{watch.Elapsed.TotalMilliseconds:0} ms ({attempts.Count / watch.Elapsed.TotalSeconds:0} attempts a second)";
        TestContext.Current.TestOutputHelper?.WriteLine(report);
        await File.WriteAllTextAsync(Path.Combine(Path.GetTempPath(), "booker-load.txt"), report + Environment.NewLine, Ct);
    }
}
