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

## Phase 2: Template configuration and SQL script migrations

| | |
|---|---|
| Execution date | 20 Dec 2026, 16:20 UTC |
| Environment | Cloud workspace, Ubuntu 24.04; .NET SDK 10.0.116; SQL Server 2022 (16.0.4335.5) in Docker; Chromium (Playwright build 1243, pre-installed) |
| Build command | `dotnet build Booker.sln` |
| Build result | Succeeded, 0 warnings, 0 errors |
| Test command | `dotnet test --project tests/<project> --no-build` for each project, with `BOOKER_TEST_SQL_ADMIN` and `BOOKER_E2E_CHROMIUM` set |
| Result | **284 passed, 0 failed, 0 skipped** |

| Project | Tests | Result |
|---|---|---|
| Booker.UnitTests | 170 | Passed |
| Booker.ArchitectureTests | 40 | Passed |
| Booker.IntegrationTests | 67 | Passed |
| Booker.EndToEndTests | 7 | Passed |

Earlier full run the same afternoon (`dotnet test --solution Booker.sln`): 283 passed, 1 failed.
`DatabaseSecurityTests.Seed_data_is_deployed` expected 2 journalled seed scripts but Phase 2 adds
three more; the test now counts the files in `database/seed`. During development the migrator also
stopped on an OPENJSON collation conflict in `KB_SP_TemplateVersion_Import`, fixed before the runs above.

Migration runner checked by hand against a scratch database: first run applied every script and
published both templates; the second run applied only `security/Grants.sql` and reported both
templates unchanged; a direct `UPDATE` of a published template version as `sa` failed with error 50410.

## Phase 3: Core business management

| | |
|---|---|
| Execution date | 21 Dec 2026 |
| Environment | Cloud workspace, Ubuntu 24.04; .NET SDK 10.0.116; SQL Server 2022 (16.0.4335.5) in Docker; Chromium (Playwright build 1243, pre-installed) |
| Build command | `dotnet build Booker.sln` |
| Build result | Succeeded, 0 warnings, 0 errors |
| Test command | `dotnet test --solution Booker.sln --no-build`, with `BOOKER_TEST_SQL_ADMIN` and `BOOKER_E2E_CHROMIUM` set |
| Result | **326 passed, 0 failed, 0 skipped** |

| Project | Tests | Result |
|---|---|---|
| Booker.UnitTests | 184 | Passed |
| Booker.ArchitectureTests | 40 | Passed |
| Booker.IntegrationTests | 92 | Passed |
| Booker.EndToEndTests | 10 | Passed |

New in Phase 3: `ManagementRulesTests` (14 unit), `BusinessManagementTests` (14 integration: CRUD and
cross-business attacks per aggregate, onboarding step, salon vs driving instructor features),
`ManagementWebTests` (11 integration: pages render, resources page 404 without the capability, another
business's records give 404 and posts change nothing), `Phase3JourneyTests` (3 end to end: salon
onboarding and clients, driving instructor resuming onboarding and adding students with a level field,
French at 375 px with no horizontal overflow).

SQL Server 2019 check (for the `0003` fix, PR #4): all migrations applied on SQL Server 2019 CU32 in
Docker and on a 2022 database at compatibility level 130; the 81 integration tests that existed at the
time passed against 2019.

Failures found during development and fixed before the runs above: dictionary form parameters bound the
antiforgery token; custom field inputs had the wrong name prefix; an unhandled not-found error gave a 500
instead of a 404; integer ids were read as 64-bit.

## Phase 4: Generic booking engine

| | |
|---|---|
| Execution date | 21 Dec 2026 |
| Environment | Cloud workspace, Ubuntu 24.04; .NET SDK 10.0.116; SQL Server 2022 (16.0.4335.5) in Docker; Chromium (Playwright build 1243, pre-installed) |
| Build command | `dotnet build Booker.sln` |
| Build result | Succeeded, 0 warnings, 0 errors |
| Test command | `dotnet test --solution Booker.sln --no-build`, with `BOOKER_TEST_SQL_ADMIN` and `BOOKER_E2E_CHROMIUM` set |
| Result | **384 passed, 0 failed, 0 skipped** |

| Project | Tests | Result |
|---|---|---|
| Booker.UnitTests | 230 | Passed |
| Booker.ArchitectureTests | 41 | Passed |
| Booker.IntegrationTests | 103 | Passed |
| Booker.EndToEndTests | 10 | Passed |

New in Phase 4:

* `BookingEngineTests` (11 integration): a salon with its real template, a workshop (technician and bay) and a
  studio (rooms with their own hourly rates) through the same engine; **20 simultaneous bookings of one stylist
  produce exactly one appointment**; 20 identical plans sent straight to the procedure: one succeeds, and a pool
  of three bikes takes exactly three; moves, resizes, stale row versions, cancellations, status flow and outbox
  events; reservations that expire and cannot then be confirmed; 10 racing requests for 3 class places; free
  times around hours, breaks, time off and bookings; command guards rolled back with the booking; another
  business's ids refused at every step.
* `BookingEngineUnitTests` (30 unit): clock changes in London and Paris, midnight-crossing hours, processing
  gaps, buffers and travel, pooled and exclusive capacity, pricing and deposits, notice, durations, capacity,
  recipients, attendee-count fields, sub-statuses, error translation.
* `EngineFreezeReviewTests` (16 unit): the 12 categories and rehearsal rooms (ENGINE_FREEZE_REVIEW.md).
* Architecture: the engine folders may not mention entitlements, plans, industries or templates.

Failures during development, fixed before the run above: two test set-up mistakes (a class booked after the
instructor's hours; a test that built the booking service with the wrong constructor arguments).

The migration was also applied to a Phase 3 database at compatibility level 130 (upgrade path) on SQL Server 2022.

