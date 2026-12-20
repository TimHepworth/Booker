# Booker Test Results

Record every test run here: command, execution date, result, failures and environment.
Never record a result that was not actually produced (spec §44).

## Phase 0: Architecture

| | |
|---|---|
| Test command | None |
| Execution date | 20 Dec 2026 |
| Result | No tests executed. Phase 0 produces documentation only and no code exists yet |
| Failures | Not applicable |
| Environment | Cloud workspace: Ubuntu 24.04, Node 22, Docker; no .NET SDK installed |

## Phase 1: Foundation

| | |
|---|---|
| Execution date | 20 Dec 2026, 14:16 UTC |
| Environment | Cloud workspace, Ubuntu 24.04; .NET SDK 10.0.116; SQL Server 2022 CU28 (16.0.4335.5) in Docker; Chromium 158 (Playwright build 1243, pre-installed) |
| Build command | `dotnet build Booker.sln` |
| Build result | Succeeded, 0 warnings, 0 errors |
| Test command | `dotnet test --solution Booker.sln` with `BOOKER_TEST_SQL_ADMIN` pointing at the SQL Server container and `BOOKER_E2E_CHROMIUM` at the pre-installed Chromium |
| Result | **147 passed, 0 failed, 0 skipped** |
| Failures | None in the final run |

| Project | Tests | Result | Duration |
|---|---|---|---|
| Booker.UnitTests | 59 | Passed | 1.6 s |
| Booker.ArchitectureTests | 39 | Passed | 1.6 s |
| Booker.IntegrationTests | 43 | Passed | 15.9 s |
| Booker.EndToEndTests | 6 | Passed | 19.9 s |

The integration tests were also run without `BOOKER_TEST_SQL_ADMIN`, so the fixture started its own
SQL Server with Testcontainers: `dotnet test --project tests/Booker.IntegrationTests`, 43 passed.

Failures seen during development, all fixed before the final run (details in PROGRESS.md):

* E2E: registration blocked by the terms checkbox validation.
* E2E: saved language ignored when signing in on a new browser.
* Integration: 500 on error status pages (tenant context set twice).
* Integration: `EXECUTE` permission denied on `KB_TT_IdList`.
* Integration: cancellation surfaced as `DataAccessException`.

Not covered yet: performance tests (later phases), accessibility audit tooling, and browsers
other than Chromium.
