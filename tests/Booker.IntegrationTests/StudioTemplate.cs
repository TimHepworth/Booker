using Booker.Application.Configuration;
using Booker.Application.Templates;
using Booker.Tests.Shared;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>
/// A resource-column template (music rehearsal rooms, from TEMPLATE_SCHEMA §9) for diary and combination tests, on a
/// test-only industry in the throwaway test database. Its fixed shape (one room type, a musicians field that counts
/// attendees) keeps those tests independent of the real <c>studio.creative</c> template, which Phase 7 added.
/// </summary>
internal static class StudioTemplate
{
    public const short IndustryId = 9901;
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly HashSet<string> Ready = [];

    public static async Task ApplyAsync(Func<Task<SqlConnection>> openAdmin, IServiceProvider services, int tenantId, long userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(openAdmin);
        await EnsureAsync(openAdmin, services, ct);
        using var scope = services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<TenantConfigurationService>().ApplyIndustryAsync(tenantId, userId, IndustryId, ct);
    }

    private static async Task EnsureAsync(Func<Task<SqlConnection>> openAdmin, IServiceProvider services, CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        try
        {
            await using var connection = await openAdmin();
            if (Ready.Contains(connection.Database))
            {
                return;
            }

            await using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    IF NOT EXISTS (SELECT 1 FROM dbo.KB_Industries WHERE IndustryId = 9901)
                        INSERT dbo.KB_Industries (IndustryId, Code, BusinessCategoryId, SortOrder) VALUES (9901, 'TestRehearsalRooms', 11, 990);
                    """;
                await command.ExecuteNonQueryAsync(ct);
            }

            var json = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot.Find(), "tests", "Shared", "Templates", "test.rehearsal-rooms.v1.json"), ct);
            using var scope = services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<TemplateImporter>().ImportAsync(json, publish: true, cancellationToken: ct);
            scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>().Remove("kb:industries");
            Ready.Add(connection.Database);
        }
        finally
        {
            Gate.Release();
        }
    }
}
