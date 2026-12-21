# Booker Progress

_Last updated: 21 Dec 2026_

## Current phase

**Phase 3: Core business management**, implemented and tested, **awaiting Tim's review**.
Phases 0–2 are merged (PR #1, #2, #3). PR #4 fixes migration `0003` for SQL Server 2019.

## Build status

`dotnet build Booker.sln`: succeeded, 0 warnings, 0 errors (21 Dec 2026). All 326 tests pass.
See [TEST_RESULTS.md](TEST_RESULTS.md).

## Phase 3 completion report (spec §45)

| | |
|---|---|
| **PHASE** | 3: Core business management |
| **STATUS** | Complete, pending review |
| **IMPLEMENTED** | Locations (address, time zone, weekly opening hours with split hours, closures by date); staff (directory, link to a user, colour, bookable, working hours and breaks, time off by kind, services, locations); services (categories, duration, pricing modes allowed by the template, price, buffers, capacity for group services, staff and resource requirements, online visibility, colour); resources (types copied from the template, capacity, weekly availability, closures; only with the `ResourceAllocation` capability); customers (paged search, create, edit, archive, address when the template needs it, reminder preferences, extra contacts, notes including confidential, service recipients with template custom fields, history from the audit log); onboarding wizard for spec §17 steps 3–9, resumable, filled from template defaults; dashboard "continue setting up" card; navigation labels from terminology |
| **DATABASE OBJECTS CREATED** | Migration `0004_Business_Management.sql`: 20 tables (see DATABASE §4.3–4.7 "as built"), table types `KB_TT_WeeklyInterval` and `KB_TT_ServiceRequirement`, index on `KB_AuditLogs`; 48 new `KB_SP_` procedures (108 in total); `KB_SP_Tenant_ApplyTemplate` now copies resource types |
| **FILES CREATED OR MODIFIED** | `database/migrations/0004_*`, `database/stored-procedures/**`; `src/Booker.Domain/Management/**`; `src/Booker.Application/Management/**`; repositories, `KbProcedures`, `ParameterBuilder`, `DbRecord` in Infrastructure; Web controllers (Locations, Staff, Services, Resources, Customers, Onboarding), `ManagementControllerBase`, `BookerExceptionFilter`, view models, views and shared editors (week, colour, address, custom fields, closures), `site.css`, `tools/generate-resx.py` and RESX (about 200 keys in English and French); tests in all four projects; docs: PROGRESS, DECISIONS (ADR-034 to 039), DATABASE, TEST_RESULTS |
| **TESTS EXECUTED** | 326: unit 184, architecture 40, integration 92, end-to-end 10. All passed |
| **BUILD RESULT** | Succeeded, 0 warnings |
| **ARCHITECTURAL COMPLIANCE** | Pass: no inline SQL, every procedure catalogued, edits touching several tables run in one transaction |
| **STORED PROCEDURE COMPLIANCE** | Pass: naming, no dynamic SQL, every procedure takes `@TenantId` and checks ownership of every id it is given |
| **TENANT ISOLATION** | Pass: for every aggregate, another business's owner gets "not found" on read and write, and posts to another business's records change nothing (database and web tests) |
| **THEME COMPLIANCE** | Pass: colours are palette keys mapped to tokens; architecture tests (no literal colours, no inline styles) pass |
| **LOCALISATION COMPLIANCE** | Pass: en/fr parity; French layout checked at 375 px with no horizontal overflow (end to end) |
| **INDUSTRY INDEPENDENCE** | Pass: screens are driven by capabilities (ADR-034); a salon and a driving instructor go through the same onboarding and customer screens with different terms and fields (end to end) |
| **KNOWN ISSUES** | See below |
| **NEXT PHASE** | Phase 4: Generic booking engine, after review |

### Phase 3 notes and known limitations

* Errors in a service recipient's custom fields show only as a message at the top of the page, not
  beside the field.
* `KB_SP_CustomFieldValue_Set` (Phase 2) does not check that the entity belongs to the business. The
  controllers only save values after a write that proves ownership, in the same transaction. The
  procedure should get its own check.
* Staff hours per location are stored but not offered on screen (all hours apply at every location).
* Per-service resource capacity, per-resource prices, service areas and packages are deferred (DATABASE).
* Apart from onboarding step 8, there is still no screen for a business to change its overridable
  settings or its own terms.
* Tim's development server is SQL Server 2019 RTM. The migrations now run on 2019 (PR #4), but later
  cumulative updates fixed UTF-8 collation bugs, so the latest CU is recommended (ADR-039).

## Phase 2 completion report (spec §45)

| | |
|---|---|
| **PHASE** | 2: Template configuration (plus the switch to SQL script migrations) |
| **STATUS** | Complete, pending review |
| **IMPLEMENTED** | Database updates as SQL command files: numbered migrations run once with checksums, re-runnable procedures/functions/seeds, grants on every run, and the `tools/Booker.DbMigrate` runner (`--create`, `--dry-run`, `--skip-templates`), also used by the test fixture. Capability catalogue (22 capabilities, code and seed kept in step by a test); template JSON format 1.0 with `TemplateValidator` (strict types plus ~60 cross-field rules with stable codes); import, publish, retire, find, get and export of template versions; immutability of published versions in procedures and triggers; `salon.treatment` and `education.lessons` templates (13 industries) published by the runner; business categories, industries and their EN/FR names; applying an industry to a business (pins the version, copies fields); configuration resolver (template, overrides, capability defaults, subscription filter placeholder for Phase 9) with caching; validated business overrides; terminology with the business → industry → template → platform fallback per culture; custom field definitions, options, labels and values; settings page industry choice; dashboard card with industry, template and resolved terms |
| **DATABASE OBJECTS CREATED** | Migration `0003_Template_Configuration.sql`: 22 tables (`KB_BusinessCategories`, `KB_Capabilities`, `KB_CapabilityFeatureRequirements`, `KB_DiaryTemplates`, `KB_DiaryTemplateVersions`, `KB_Industries`, `KB_DiaryTemplateFeatures`, `KB_TemplateDefaultResourceTypes`, `KB_TemplateDefaultServices`, `KB_TemplateServiceRequirements`, `KB_TemplateFieldDefinitions`, `KB_TemplateFieldOptions`, `KB_TemplateStatuses`, `KB_IndustryTerminology`, `KB_Translations`, `KB_TenantTemplateOverrides`, `KB_TenantTerminology`, `KB_CustomFieldDefinitions`, `KB_CustomFieldLabels`, `KB_CustomFieldOptions`, `KB_CustomFieldOptionLabels`, `KB_CustomFieldValues`); `KB_Tenants.IndustryId` and `TemplateVersionId`; 10 immutability triggers; table types `KB_TT_CultureText`, `KB_TT_FieldOption`; function `KB_FN_MemberHasPermission`; 19 new `KB_SP_` procedures (60 in total); seeds for categories, capabilities and industries |
| **FILES CREATED OR MODIFIED** | `database/migrations/**`, `database/runner/**`, `database/functions/**`, `database/stored-procedures/**` (all now `CREATE OR ALTER`), `database/seed/**` including `seed/templates/*.json`, `database/security/Grants.sql`; removed `database/Booker.Database.sqlproj` and its folders; `tools/Booker.DbMigrate/**`; `src/Booker.Domain/Configuration/**`, `src/Booker.Application/Templates/**`, `src/Booker.Application/Configuration/**`, new repositories in `src/Booker.Infrastructure/Repositories`, `KbProcedures`, `ParameterBuilder`, `DbRecord`, `SqlErrorTranslator` (50410); `src/Booker.Web/Configuration/**`, settings and dashboard views, RESX (`Term.*`, settings and dashboard keys); tests in all four projects; docs: DECISIONS (ADR-005 revised, ADR-031 to 033), DATABASE §9, ARCHITECTURE, TEMPLATE_SCHEMA, DEVELOPMENT_PLAN, README, PROGRESS, TEST_RESULTS |
| **TESTS EXECUTED** | 284: unit 170, architecture 40, integration 67, end-to-end 7. All passed |
| **BUILD RESULT** | Succeeded, 0 warnings |
| **ARCHITECTURAL COMPLIANCE** | Pass: no inline SQL (the runner only executes the files in `/database`); every procedure catalogued; migrations contain no procedures; repeatable files use `CREATE OR ALTER` |
| **STORED PROCEDURE COMPLIANCE** | Pass: naming, no dynamic SQL, executed by the application login only through `kb_app_executor` grants |
| **TENANT ISOLATION** | Pass: another business's owner cannot apply a template, set overrides or terms, use custom field definitions or read values of a business they don't belong to (database-enforced, tested) |
| **THEME COMPLIANCE** | Pass: new views use existing components and tokens only |
| **LOCALISATION COMPLIANCE** | Pass: en/fr parity for new keys; templates must carry every term and text in both cultures (validator); industry and category names in both languages; E2E checks terms in English and French |
| **INDUSTRY INDEPENDENCE** | Pass: an architecture test reads every template, industry and category code from the seed files and fails if any appears in `src` or `tools`; no code compares industry or template codes. Both templates resolve through the same generic code |
| **KNOWN ISSUES** | See below |
| **NEXT PHASE** | Phase 3: Core business management, after review |

### Phase 2 notes and known limitations

* **Local databases deployed from the old dacpac** have no migration journal. Drop and recreate
  them with `dotnet run --project tools/Booker.DbMigrate -- --create --connection "…"`.
* There is no screen yet for a business to change overridable settings or its own terms; the
  services, procedures and tests exist, and the screens come with the settings work in Phase 3.
* Resolved configuration is cached for 60 seconds per business. A change made on one server shows
  on other servers within a minute (ADR-033).
* Upgrading a business to a newer template version with a compatibility report is not built; a
  business can re-apply its industry, which pins the current version and adds new fields only.
* The migration runner has no build-time check that procedures match tables (the dacpac had one).
  The integration tests deploy every script to a fresh database on every run, which catches it.
* Bugs found by the Phase 2 tests and fixed: OPENJSON key/value columns use a binary collation,
  so comparisons with table codes failed until `COLLATE DATABASE_DEFAULT` was added; the
  integration tests' seed-script count was hard-coded.

## Phase 1 completion report (spec §45)

| | |
|---|---|
| **PHASE** | 1: Foundation |
| **STATUS** | Complete, pending review |
| **IMPLEMENTED** | Solution and SQL project; stored-procedure data layer (`IDatabaseExecutor`, `StoredProcedure`, `ParameterBuilder`, `DbRecord`, `MultiResultReader`, `SqlSession` unit of work, `SqlErrorTranslator`, `KbProcedures`); ASP.NET Core Identity on custom `KB_SP_` stores (users, platform roles, claims, logins, tokens, lockout, security stamp, 2FA storage); SQL data protection key ring; registration with business creation, email confirmation (development mailbox), login, logout, lockout, password reset and change; tenancy (business registration with unique slug, verified tenant context, business switching, permission policies); marketing and app layouts; light/dark/system themes without flash; English and French with saved preference and a JS i18n bundle; security headers with CSP nonces; rate limiting on authentication |
| **DATABASE OBJECTS CREATED** | 16 tables (`KB_Users`, `KB_UserClaims`, `KB_UserLogins`, `KB_UserTokens`, `KB_PlatformRoles`, `KB_UserPlatformRoles`, `KB_PlatformRoleClaims`, `KB_Tenants`, `KB_Roles`, `KB_Permissions`, `KB_RolePermissions`, `KB_TenantUsers`, `KB_UserPreferences`, `KB_DataProtectionKeys`, `KB_AuditLogs`, `KB_SchemaVersions`); 8 indexes; table type `KB_TT_IdList`; role `kb_app_executor`; 41 `KB_SP_` procedures; seed data for 5 business roles, 12 permissions and the platform administrator role |
| **FILES CREATED OR MODIFIED** | `Booker.sln`, `global.json`, `Directory.Build.props`, `Directory.Packages.props`, `.editorconfig`, `.gitignore`, `README.md`; `database/**`; `src/Booker.Domain/**`, `src/Booker.Application/**`, `src/Booker.Infrastructure/**`, `src/Booker.Web/**`; `tests/**` (4 test projects); `tools/create-app-login.sql`, `tools/generate-resx.py`; docs: PROGRESS, TEST_RESULTS, DECISIONS, ARCHITECTURE, DATABASE, PRICING |
| **TESTS EXECUTED** | 147: unit 59, architecture 39, integration 43, end-to-end (Playwright Chromium) 6. All passed |
| **BUILD RESULT** | Succeeded, 0 warnings (warnings are errors in `src/`) |
| **ARCHITECTURAL COMPLIANCE** | Pass: layering tests; no EF; Roslyn scan finds no SQL strings, no `CommandType.Text`, no `AddWithValue`, `CommandText` only in the executor |
| **STORED PROCEDURE COMPLIANCE** | Pass: every catalogued procedure exists, follows `KB_SP_<Entity>_<Action>`, has no dynamic SQL; the runtime login can execute procedures but is refused `SELECT`/`UPDATE`/`DELETE` on tables (tested) |
| **TENANT ISOLATION** | Pass: a user cannot list, switch to, update or point preferences at another owner's business (repository, database and web tests); switching to a non-member business returns access denied |
| **THEME COMPLIANCE** | Pass: colours only in `tokens.css`; no inline styles; theme applies before first paint and follows the user to a new browser (E2E); system theme follows the OS (E2E) |
| **LOCALISATION COMPLIANCE** | Pass: en/fr key and placeholder parity; every key used exists; no hard-coded view text; saved language wins over the browser's on a new device (E2E) |
| **INDUSTRY INDEPENDENCE** | Pass: no industry terms in Domain, Application, Infrastructure or procedures (test). No booking engine yet |
| **KNOWN ISSUES** | See below |
| **NEXT PHASE** | Phase 2: Template configuration (after review) |

### Bugs found and fixed by the Phase 1 tests

1. The "I agree to the terms" checkbox always failed browser validation, so nobody could register
   from a browser. Replaced `[Range(true, true)]` with a `MustBeTrue` validator and client adapter.
2. Signing in on a new device showed the browser's language instead of the saved one, because
   localisation ran before authentication. Pipeline reordered (ADR-030).
3. Error status pages re-ran the tenant middleware in the same request and crashed with a 500.
4. The application role could not use table-valued parameter types; `Grants.sql` now grants
   `EXECUTE` on every `KB_TT_` type.
5. A cancelled request was reported as a database error; it is now an `OperationCanceledException`.
6. Forms now declare `asp-antiforgery="true"` explicitly, with an architecture test.

### Known issues and limitations

* **Email** is only written to the development mailbox. A real provider is needed before any
  public environment (planned with notifications; see DEVELOPMENT_PLAN).
* **Two-factor authentication**: the stores persist authenticator keys and recovery codes, but
  there is no 2FA set-up page yet.
* **Data protection keys** are stored in SQL Server unencrypted at rest (ASP.NET logs a warning).
  Production needs a certificate or key vault to protect them (Phase 15, deployment).
* **Staff invitations** to an existing business are not built yet (Phase 3, staff).
* End-to-end tests ran here with the Chromium already in this environment; on a new machine
  Playwright's browser must be installed once (README).

## Environment inspection (20 Dec 2026)

| Item | Finding |
|---|---|
| Repository | `TimHepworth/Booker`, branch `main` with one commit containing `README.md`. CLAUDE.md and BOOKER_SPECIFICATION.md were supplied by Tim as uploads and added in the Phase 0 branch |
| Existing code | None. Nothing to preserve |
| Cloud workspace | Ubuntu 24.04, Node 22, Docker available; **no .NET SDK, no SQL Server tools** |
| Tim's environment | Visual Studio 2026 (includes .NET 10 SDK and SQL project support) |
| Current .NET LTS | .NET 10 (10.0.4xx SDK); .NET 11 is STS |
| Package versions checked | Microsoft.Data.SqlClient 8.0.0, Microsoft.Build.Sql 2.4.0, SqlPackage 170.6, Stripe.net 53.3, Twilio 8.3, xUnit v3 4.0, Testcontainers.MsSql 4.17, ArchUnitNET 0.13.5, Playwright 1.66, Bootstrap 5.3.9, Bootstrap Icons 1.13.2, jQuery 4.1.0 |

## Phase 0 completion report (spec §45)

| | |
|---|---|
| **PHASE** | 0: Architecture |
| **STATUS** | Complete, pending review |
| **IMPLEMENTED** | Architecture documentation (no code, as required for Phase 0) |
| **DATABASE OBJECTS CREATED** | None (schema designed in DATABASE.md; objects are created from Phase 1) |
| **FILES CREATED OR MODIFIED** | `CLAUDE.md`, `BOOKER_SPECIFICATION.md` (added from Tim's uploads, unchanged), `docs/ARCHITECTURE.md`, `docs/DATABASE.md`, `docs/TEMPLATE_SCHEMA.md`, `docs/DEVELOPMENT_PLAN.md`, `docs/DECISIONS.md`, `docs/PRICING.md`, `docs/SMS.md`, `docs/PROGRESS.md`, `docs/TEST_RESULTS.md` |
| **TESTS EXECUTED** | None (no code exists) |
| **BUILD RESULT** | Not applicable (no solution yet) |
| **ARCHITECTURAL COMPLIANCE** | Pass (design review against spec, see checklist below) |
| **STORED PROCEDURE COMPLIANCE** | Pass (design): executor accepts only `dbo.KB_SP_*` procedure values; no text overload |
| **TENANT ISOLATION** | Pass (design): server-side tenant context, `@TenantId` on every procedure, composite FKs, attack tests planned |
| **THEME COMPLIANCE** | Pass (design): tokens, no-flash script, palette keys, both modes tested |
| **LOCALISATION COMPLIANCE** | Pass (design): RESX + terminology + JS bundle, culture/currency independent |
| **INDUSTRY INDEPENDENCE** | Pass (design): rehearsal-rooms walkthrough uses configuration only (TEMPLATE_SCHEMA §9) |
| **KNOWN ISSUES** | Open questions listed below |
| **NEXT PHASE** | Phase 1: Foundation (after review) |

Pass/Fail entries for Phase 0 are design assessments only. They will be re-verified by
executed tests from Phase 1 onwards.

## Phase 0 review against the specification

| Spec Phase 0 item | Where |
|---|---|
| Solution structure | ARCHITECTURE §3 |
| SQL Server schema | DATABASE §4 |
| Stored procedure conventions | DATABASE §2, §6, §7 |
| Generic ADO.NET executor | ARCHITECTURE §5 |
| Custom Identity stores | ARCHITECTURE §6 |
| Tenant isolation | ARCHITECTURE §4, DATABASE §3 |
| Generic booking engine | ARCHITECTURE §7 |
| Diary template schema | TEMPLATE_SCHEMA |
| Subscription entitlements | ARCHITECTURE §9, PRICING |
| Stripe integration boundaries | ARCHITECTURE §10 |
| SMS credit wallet | ARCHITECTURE §11, SMS |
| Localisation | ARCHITECTURE §12 |
| Themes | ARCHITECTURE §13 |
| Testing strategy | ARCHITECTURE §15 |
| ARCHITECTURE.md, DATABASE.md, TEMPLATE_SCHEMA.md, DEVELOPMENT_PLAN.md | `docs/` |
| Critical acceptance test (new industry without engine change) | ARCHITECTURE §8.1, TEMPLATE_SCHEMA §9 |

Tim's Phase 0 focus points:

1. All database access uses `KB_SP_` procedures: ARCHITECTURE §5.1, DATABASE §1, §7.
2. No inline SQL in runtime code: `StoredProcedure` type, Roslyn architecture test (ADR-006, ADR-021).
3. New industries through configuration: capability catalogue, templates, rehearsal-rooms walkthrough.
4. Localisation and themes are foundational: both are in Phase 1, not deferred (DEVELOPMENT_PLAN).
5. Entitlements and SMS independent of the engine: resolver filtering, `IBookingCommandGuard`,
   outbox events, namespace tests (ADR-003).

## Completed requirements

* Phase 0 architecture documentation (merged).
* Phase 1 foundation.
* Phase 2 template configuration and SQL script migrations.
* Phase 3 core business management (this report).

## Outstanding requirements

* Phases 4–15 (see DEVELOPMENT_PLAN.md).
* Phase 1 follow-ups listed under known issues.
* Commit DEPLOYMENT.md in Phase 15.

## Open questions for Tim

| # | Question | Proposed default | Needed by |
|---|---|---|---|
| Q1 | Hosting target | Host-agnostic design; Azure UK South suggested | Phase 15 |
| Q3 | Stripe Connect account configuration | Direct charges, business as merchant (ADR-017) | Phase 10 |
| Q4 | SMS sender identity | Alphanumeric sender id | Phase 12 |
| Q5 | Travel time source | Configured buffers; mapping API later | Phase 6 |
| P1 | EUR prices for plans and SMS packages | Tim sets them in Stripe | Phase 10 |

## Next action

Tim reviews the Phase 3 pull request and PR #4. After approval, Phase 4 (Generic booking engine) starts.
