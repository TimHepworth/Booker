
// Booker database updater: applies the SQL command files in /database, then imports and publishes the
// platform templates in /database/seed/templates.
//   dotnet run --project tools/Booker.DbMigrate -- [--connection "<connection string>"] [--create] [--dry-run] [--verify] [--database-folder <path>] [--skip-templates]
//                                                 [--grant-platform-admin <email>]
// The connection string can also come from the BOOKER_DB_CONNECTION environment variable, which keeps
// passwords out of shell history. Use a deployment login (db_owner), never the application login.
using Microsoft.Extensions.DependencyInjection;

namespace Booker.DbMigrate;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var arguments = args.ToList();
        string? Option(string name)
        {
            var index = arguments.IndexOf(name);
            return index >= 0 && index + 1 < arguments.Count ? arguments[index + 1] : null;
        }

        if (arguments.Contains("--help") || arguments.Contains("-h"))
        {
            Console.WriteLine("Usage: Booker.DbMigrate [--connection <cs>] [--create] [--dry-run] [--verify] [--database-folder <path>] [--skip-templates] [--grant-platform-admin <email>]");
            Console.WriteLine("  --connection       Deployment connection string (or set BOOKER_DB_CONNECTION).");
            Console.WriteLine("  --create           Create the database if it does not exist.");
            Console.WriteLine("  --dry-run          List the scripts that would run, and change nothing.");
            Console.WriteLine("  --verify           Check that the database matches the folder; exit 4 if not. Changes nothing.");
            Console.WriteLine("  --database-folder  The /database folder (found automatically from the current folder).");
            Console.WriteLine("  --skip-templates   Apply the scripts only; do not import the template files.");
            Console.WriteLine("  --grant-platform-admin  After updating, make the registered user with this email a platform administrator.");
            return 0;
        }

        var connection = Option("--connection") ?? Environment.GetEnvironmentVariable("BOOKER_DB_CONNECTION");
        if (string.IsNullOrWhiteSpace(connection))
        {
            await Console.Error.WriteLineAsync("No connection string. Pass --connection or set BOOKER_DB_CONNECTION.");
            return 2;
        }

        try
        {
            var folder = Option("--database-folder") ?? ScriptCatalog.FindDatabaseFolder(Directory.GetCurrentDirectory());
            var migrator = new DatabaseMigrator(folder, Console.Out);
            if (arguments.Contains("--create"))
            {
                await migrator.CreateDatabaseIfMissingAsync(connection);
            }

            if (arguments.Contains("--verify"))
            {
                // Deployment verification (Phase 15): changes nothing; exit code 4 when the database is behind the folder.
                var check = await migrator.MigrateAsync(connection, dryRun: true);
                var behind = check.Pending.Where(name => !name.StartsWith("security/", StringComparison.Ordinal)).ToList();
                var seederCheck = new TemplateSeeder(folder, Console.Out);
                Console.WriteLine(behind.Count == 0
                    ? $"verified: every migration and procedure is applied; {seederCheck.TemplateFiles().Count} template file(s) in the folder."
                    : $"not verified: {behind.Count} script(s) not applied.");
                return behind.Count == 0 ? 0 : 4;
            }

            var dryRun = arguments.Contains("--dry-run");
            await migrator.MigrateAsync(connection, dryRun);

            var seeder = new TemplateSeeder(folder, Console.Out);
            if (dryRun)
            {
                Console.WriteLine($"{seeder.TemplateFiles().Count} template file(s) would be checked and published if new.");
            }
            else if (!arguments.Contains("--skip-templates"))
            {
                await seeder.SeedAsync(connection);
            }

            if (Option("--grant-platform-admin") is { } email && !dryRun)
            {
                await using var provider = TemplateSeeder.BuildServices(connection);
                await using var scope = provider.CreateAsyncScope();
                var administration = scope.ServiceProvider.GetRequiredService<Booker.Application.Administration.IAdministrationRepository>();
                try
                {
                    var granted = await administration.GrantPlatformAdministratorAsync(email.Trim().ToUpperInvariant());
                    Console.WriteLine(granted ? "platform administrator granted" : "already a platform administrator");
                }
                catch (Booker.Domain.Exceptions.NotFoundException)
                {
                    await Console.Error.WriteLineAsync("No registered user has that email. Register first, then grant.");
                    return 3;
                }
            }

            return 0;
        }
        catch (Exception ex) when (ex is MigrationException or DirectoryNotFoundException or InvalidOperationException or Microsoft.Data.SqlClient.SqlException)
        {
            await Console.Error.WriteLineAsync("Database update failed: " + ex.Message);
            return 1;
        }
    }
}
