# Booker (KeyBooker)

Appointment booking SaaS for small businesses. Public brand: KeyBooker.

Read these before changing anything: [CLAUDE.md](CLAUDE.md), [BOOKER_SPECIFICATION.md](BOOKER_SPECIFICATION.md),
[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md), [docs/PROGRESS.md](docs/PROGRESS.md) and
[docs/DECISIONS.md](docs/DECISIONS.md).

## Layout

| Folder | Contents |
|---|---|
| `src/Booker.Domain` | Entities, value objects, domain exceptions. No dependencies |
| `src/Booker.Application` | Use cases and ports (repository interfaces) |
| `src/Booker.Infrastructure` | ADO.NET stored-procedure executor, repositories, Identity stores |
| `src/Booker.Web` | ASP.NET Core MVC app, localisation, themes |
| `database/` | SQL command files: numbered migrations, `KB_SP_` procedures, seed data, templates |
| `tests/` | Unit, architecture, integration (SQL Server) and end-to-end (Playwright) tests |
| `tools/` | `Booker.DbMigrate` (database updater), `create-app-login.sql`, `generate-resx.py` |

## Running locally (Visual Studio 2026)

You need the .NET 10 SDK and SQL Server 2022 or later (for example Developer edition, or the
`mcr.microsoft.com/mssql/server:2022-latest` container in Docker Desktop).

1. **Database.** Create or update the `Booker` database from the SQL files in `database/`
   (migrations, procedures, seed data and the industry templates):

   ```
   dotnet run --project tools/Booker.DbMigrate -- --create --connection "Server=localhost;Database=Booker;Integrated Security=True;TrustServerCertificate=True"
   ```

   Run the same command after pulling changes; it applies only what is new. Add `--dry-run` to see
   what would run. If you deployed the old dacpac before, drop that database and start again.

2. **Application login** (once per machine). The app connects as a login that can only execute
   `KB_SP_` procedures:

   ```
   sqlcmd -S localhost -d Booker -v AppLogin="booker_app" AppPassword="<choose one>" -i tools/create-app-login.sql
   ```

3. **Connection string** in user secrets, never in source control:

   ```
   dotnet user-secrets --project src/Booker.Web set "ConnectionStrings:Booker" "Server=localhost;Database=Booker;User ID=booker_app;Password=<the password>;TrustServerCertificate=True;Encrypt=True"
   ```

4. **Run** `Booker.Web`. In Development, emails (such as account confirmation) are not sent;
   open `/dev/mailbox` to read them.

## Tests

```
dotnet test --solution Booker.sln
```

* Unit and architecture tests need nothing else.
* Integration and end-to-end tests create a throwaway database. They use Docker (Testcontainers)
  by default, or an existing SQL Server if `BOOKER_TEST_SQL_ADMIN` holds an administrator
  connection string.
* End-to-end tests need Chromium for Playwright once per machine:
  `pwsh tests/Booker.EndToEndTests/bin/Debug/net10.0/playwright.ps1 install chromium`
  (or set `BOOKER_E2E_CHROMIUM` to a Chromium executable).

Results of every recorded run are in [docs/TEST_RESULTS.md](docs/TEST_RESULTS.md).
