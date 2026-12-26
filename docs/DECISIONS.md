# Booker Architectural Decisions

Each decision records the decision, reason, alternatives considered and consequences (spec
§44). Status: **Accepted** (decided in Phase 0, subject to Tim's review), **Proposed** (needs
Tim's confirmation), **Superseded**.

---

### ADR-001: Target .NET 10 LTS

* **Status:** Accepted
* **Decision:** All projects target `net10.0`.
* **Reason:** The spec requires the current supported LTS. As of 20 Dec 2026 .NET 10 is the LTS
  (supported to Nov 2028); .NET 11 is STS; .NET 8 and 9 reached end of support in Nov 2026.
  Visual Studio 2026 supports .NET 10.
* **Alternatives:** .NET 11 (STS, newer but shorter support).
* **Consequences:** Upgrade to .NET 12 LTS when released (expected Nov 2027).

### ADR-002: Four-project clean layering with ports in Application

* **Status:** Accepted
* **Decision:** Web → Application → Domain; Infrastructure implements Application ports; Web is
  the composition root.
* **Reason:** Spec §5 structure and dependency rules; keeps SqlClient, Stripe and Twilio out of
  business code and makes architecture tests straightforward.
* **Alternatives:** Feature-sliced single project (less enforceable); more projects per module
  (unnecessary for this size).
* **Consequences:** Modules are namespaces, enforced by architecture tests rather than project
  boundaries.

### ADR-003: Modules isolated by namespace and events

* **Status:** Accepted
* **Decision:** Booking, Configuration, Entitlements, Billing, Payments, Sms, Notifications,
  Tenancy, Management are separate namespaces. Booking exposes `IBookingCommandGuard` and
  outbox events; other modules plug in without the engine knowing them.
* **Reason:** Spec §47 separation; spec requirement 5 (entitlements and SMS independent of the
  engine).
* **Alternatives:** Direct calls from booking to entitlements and SMS (simple but couples them).
* **Consequences:** Slight indirection; guard ordering must be documented.

### ADR-004: SQL Server 2022+ (compat 160) as the minimum

* **Status:** Accepted
* **Decision:** Target compatibility level 160; support SQL Server 2022, 2025 and Azure SQL.
* **Reason:** `OPENJSON`, `GREATEST/LEAST`, `DATETRUNC`, and good parameter-sensitive plan
  handling; matches current Docker images for tests.
* **Alternatives:** 2019 (older features), 2025-only (narrows hosting).
* **Consequences:** Avoid 2025-only features (native JSON type, vector) unless the minimum moves.

### ADR-005: Database changes are SQL command files applied by a migration runner

* **Status:** Accepted (revised 20 Dec 2026 at Tim's request; replaces the SQL project and dacpac)
* **Decision:** Every database change is a plain SQL file in `/database`, applied by
  `tools/Booker.DbMigrate`:
  * `migrations/NNNN_Description.sql`: schema changes. Each runs once, in number order, inside a
    transaction (unless marked `-- kb:no-transaction`), and is journalled with a SHA-256 checksum in
    `KB_SchemaVersions`. Editing an applied migration, removing one, or adding one with a lower number
    than an applied one stops the update.
  * `functions/`, `stored-procedures/`, `seed/`: re-runnable files (`CREATE OR ALTER`, `MERGE`),
    applied again whenever their checksum changes.
  * `security/Grants.sql`: runs on every update.
  * `seed/templates/*.json`: imported and published through the application's own validator
    after the scripts (ADR-031).
* **Reason:** Tim wants to control updates and migrations through SQL command files. Explicit,
  reviewable scripts; the same runner builds every test database, so tests exercise the real
  deployment path.
* **Alternatives:** SQL project and dacpac (state-based; build-time reference checks, but the change
  applied to production is generated, not written); DbUp (would add a dependency for ~300 lines of code);
  EF migrations (forbidden).
* **Consequences:** No build-time check that procedures match the schema: the runner applies every
  procedure to a fresh database in the integration tests, which fails on a missing column instead.
  Never edit a migration once it has run anywhere; add a new number.

### ADR-006: Bespoke ADO.NET executor, no Dapper

* **Status:** Accepted
* **Decision:** One `IDatabaseExecutor` with explicit parameter builder and explicit row
  mapping. No micro-ORM.
* **Reason:** Spec §7 asks for one reusable ADO.NET component. A `StoredProcedure` type with no
  text overload makes inline SQL impossible by construction. Dapper accepts arbitrary SQL
  strings and maps by reflection.
* **Alternatives:** Dapper with `CommandType.StoredProcedure` (less code, weaker guarantees).
* **Consequences:** Slightly more mapping code per repository; mapping is fast and explicit.

### ADR-007: Tenant isolation via parameters, composite FKs and tests; RLS deferred

* **Status:** Accepted
* **Decision:** `@TenantId` on every tenant procedure from server-side context; composite
  `(TenantId, Id)` FKs; cross-tenant tests. SQL Server Row-Level Security not used initially.
* **Reason:** Meets spec §9 with database-enforced relationships. RLS needs session context set
  on every connection (extra round trip or pooling care) and complicates admin procedures.
* **Alternatives:** RLS with `SESSION_CONTEXT`; database per tenant (costly, against spec).
* **Consequences:** Procedure discipline is essential; architecture/integration tests check it.
  RLS can be added in Phase 15 as defence in depth.

### ADR-008: ASP.NET Core Identity core with custom ADO.NET stores

* **Status:** Accepted
* **Decision:** `AddIdentityCore` + custom user and role stores over `KB_SP_` procedures; own
  Razor account views; platform roles only in Identity, tenant roles in membership.
* **Reason:** Spec §8; tenant roles are per membership, which Identity roles don't model.
* **Alternatives:** EF stores (forbidden); tenant roles as Identity roles with tenant-prefixed
  names (fragile).
* **Consequences:** Must implement and test every store interface used, including concurrency
  stamps.

### ADR-009: Data protection keys in SQL Server

* **Status:** Accepted
* **Decision:** Custom `IXmlRepository` storing keys through `KB_SP_DataProtectionKey_*`.
* **Reason:** Cookies and tokens must survive restarts and scale-out without file shares.
* **Alternatives:** File system, Azure Blob + Key Vault.
* **Consequences:** Keys should be encrypted at rest (certificate or DPAPI-NG) in hosted
  environments; decided in Phase 15 with hosting.

### ADR-010: EXECUTE-only application role, no dynamic SQL in procedures

* **Status:** Accepted
* **Decision:** App login in `kb_app_executor` with EXECUTE grants on listed procedures only;
  procedures never use dynamic SQL.
* **Reason:** Spec §7 database security; ownership chaining requires no dynamic SQL.
* **Alternatives:** `db_datareader/writer` (too broad).
* **Consequences:** Search procedures use optional-parameter patterns with `OPTION (RECOMPILE)`.

### ADR-011: Capacity-owner row locking and denormalised allocation intervals

* **Status:** Accepted
* **Decision:** Booking procedures lock the staff/resource rows involved (`UPDLOCK`, ascending
  id order), check overlaps in allocation tables that store the blocked interval (including
  buffers), and insert in the same transaction.
* **Reason:** Correct under concurrency (spec §15), narrow locks (only contested staff or
  resources serialise), fast index seeks.
* **Alternatives:** SERIALIZABLE range locks on appointments (deadlock-prone and broad);
  `sp_getapplock` per staff (works but locks are invisible to the schema); optimistic tokens
  alone (forbidden by spec).
* **Consequences:** `BlockStartUtc/BlockEndUtc` duplicate derivable data on purpose; procedures
  maintain them on every change. Max allocation length bound keeps overlap queries seekable.

### ADR-012: BIGINT internal keys with PublicId GUIDs

* **Status:** Accepted
* **Decision:** Internal surrogate keys are `BIGINT IDENTITY`; exposed entities also get a
  sequential `UNIQUEIDENTIFIER PublicId`.
* **Reason:** Narrow, fast clustered keys; non-enumerable identifiers in URLs and public pages.
* **Alternatives:** GUID primary keys (wider indexes); ints everywhere (enumerable).
* **Consequences:** Repositories resolve `PublicId → Id` within the tenant.

### ADR-013: `KB_TT_` prefix for table types

* **Status:** Accepted
* **Decision:** User-defined table types are named `KB_TT_<Name>`.
* **Reason:** The spec defines prefixes for tables, procedures and functions only; a distinct
  prefix keeps naming tests simple and avoids confusion with tables.
* **Consequences:** Naming architecture test includes this rule.

### ADR-014: Generic requirement model with offsets

* **Status:** Accepted
* **Decision:** Services declare requirements (staff/resource, quantity, offset, duration);
  allocations hold each requirement's own interval.
* **Reason:** Covers all five diary behaviours and cases like colour processing gaps,
  technician + bay, instructor + studio + participants, without industry logic.
* **Alternatives:** Fixed columns on appointments (StaffId, ResourceId) – cannot express
  hybrids.
* **Consequences:** Slightly more complex availability maths, fully unit-tested.

### ADR-015: Group bookings as appointments with capacity and attendees

* **Status:** Accepted
* **Decision:** One appointment table for one-to-one and group sessions; customers always
  attach as attendees.
* **Reason:** One engine, one diary, one set of procedures.
* **Consequences:** "Customer" on a one-to-one appointment is the primary attendee.

### ADR-016: Stripe.net with pinned API version; refetch on webhook

* **Status:** Accepted
* **Decision:** Use Stripe.net (its pinned API version); webhook inbox with unique event id;
  re-fetch objects before applying state.
* **Reason:** Idempotency and out-of-order tolerance (spec §23).
* **Consequences:** Extra API call per relevant event; acceptable volume.

### ADR-017: Direct charges on connected accounts, zero platform fee by default

* **Status:** Accepted (Phase 10: Standard accounts, see ADR-077)
* **Decision:** Customer payments are direct charges on the business's connected account;
  `ApplicationFeeBasisPoints` defaults to 0.
* **Reason:** Spec §24 prefers the business as merchant; keeps SaaS revenue separate.
* **Alternatives:** Destination charges (platform is merchant of record).
* **Consequences:** Refunds and disputes are the business's responsibility; Connect onboarding
  is required before payments.

### ADR-018: Append-only SMS ledger with cached wallet balances

* **Status:** Accepted
* **Decision:** Ledger entries are immutable; wallet row caches balances; both updated in one
  locked transaction with idempotency keys.
* **Reason:** Spec §26 atomicity, auditability, no negatives.
* **Consequences:** Nightly reconciliation verifies cache = ledger.

### ADR-019: SQL-backed job queue and outbox, workers hosted in the web app

* **Status:** Accepted
* **Decision:** `KB_JobQueue`, `KB_OutboxEvents`, `KB_NotificationQueue` with lease-based
  dequeue procedures; `BackgroundService` workers in `Booker.Web`.
* **Reason:** Spec §30 forbids inline SQL from job libraries; one deployable is cheapest.
* **Alternatives:** Hangfire/Quartz (own SQL); Azure Service Bus (extra cost/infrastructure).
* **Consequences:** Workers can move to a separate host later; polling uses adaptive backoff.

### ADR-020: Bespoke diary component instead of a calendar library

* **Status:** Accepted (confirmed by Tim, 20 Dec 2026)
* **Decision:** Build the diary as Booker's own ES module set on Bootstrap and jQuery.
* **Reason:** Staff/resource column views in the leading library (FullCalendar) are in the
  commercial Premium tier; the diary must follow template configuration, terminology, tokens
  and accessibility rules closely; the spec discourages heavy dependencies.
* **Alternatives:** FullCalendar Premium (faster to build, annual licence cost, less control);
  other libraries (similar trade-offs).
* **Consequences:** Phase 5 is the largest UI phase. No calendar licence cost.

### ADR-021: Architecture tests with reflection plus Roslyn scanning

* **Status:** Accepted (revised in Phase 1)
* **Decision:** Dependency rules use plain reflection over referenced assemblies; a Roslyn-based
  test parses every C# file in `src/` for SQL in string literals and forbidden APIs
  (`CommandType.Text`, `CommandText` outside the executor, `AddWithValue`, EF packages). Further
  tests check the SQL project files (prefixes, file names, no dynamic SQL, no table grants) and
  the views (no inline styles, no literal colours, antiforgery on every POST form, no hard-coded
  text), and that the engine layers contain no industry terms.
* **Reason:** Spec §40 needs both type-level and source-level checks. In Phase 1 ArchUnitNET was
  dropped: the layering rules Booker needs are a few lines of reflection, and one fewer
  dependency keeps upgrades simple.
* **Alternatives:** ArchUnitNET (richer fluent rules, extra dependency).
* **Consequences:** Small maintenance cost for the SQL keyword patterns.

### ADR-022: SQL allowed in test projects only

* **Status:** Accepted
* **Decision:** Test projects may contain SQL for setup and assertions; runtime projects may
  not.
* **Reason:** Spec forbids inline SQL in **runtime** code; tests need to inspect state
  directly.
* **Consequences:** Architecture tests scan only `src/`.

### ADR-023: Time-zone logic in C#, UTC in SQL

* **Status:** Accepted
* **Decision:** Store instants in UTC and local rules with IANA ids; all conversions in C#.
* **Reason:** SQL Server `AT TIME ZONE` uses Windows ids and is slow in set-based checks; .NET 10
  handles IANA ids and DST cleanly.
* **Consequences:** `KB_FN_` working-time functions operate on pre-resolved data only.

### ADR-024: Palette keys instead of raw colours

* **Status:** Accepted
* **Decision:** Staff, service, status and template colours are palette keys with light and
  dark variants.
* **Reason:** Spec §19 (no scattered hard-coded colours, readable contrast in both themes).
* **Consequences:** Businesses choose from a curated palette, not arbitrary hex.

### ADR-025: Templates stored relationally, JSON for import/export

* **Status:** Accepted
* **Decision:** Template JSON is validated and shredded into tables; source JSON kept for
  export/audit only; capability parameters are schema-validated JSON per capability.
* **Reason:** Spec §13 (SQL storage, JSON for import/export, no fragile property bags).
* **Consequences:** Import/export procedures must stay in sync with the schema version.

### ADR-026: Executor takes a `ParameterBuilder`, not a callback

* **Status:** Accepted (Phase 1)
* **Decision:** `IDatabaseExecutor` methods take a `ParameterBuilder?` with explicitly typed and
  sized methods (`Int`, `NVarChar(name, value, size)`, `Structured` for `KB_TT_` types). No
  `AddWithValue`, no untyped parameters. Local `DateTime` values are rejected.
* **Reason:** Typed parameters avoid implicit conversions and plan-cache bloat; a value object is
  easier to unit test than a callback.
* **Consequences:** Repositories build parameters fluently; parameter types are unit tested.

### ADR-027: Execute grants applied by a deployment script

* **Status:** Accepted (Phase 1)
* **Decision:** `kb_app_executor` is created by migration 0002; `security/Grants.sql` runs on every update
  and grants EXECUTE on every `KB_SP_` procedure. The runtime login is created once per
  environment with `tools/create-app-login.sql`.
* **Reason:** A new procedure is granted automatically on the next deploy, and no table
  permission ever exists for the application login (verified by integration tests).
* **Consequences:** The post-deploy script uses a cursor and dynamic `GRANT`; this is deployment
  code, not application code.

### ADR-028: jQuery 3.7.1 for validation

* **Status:** Accepted (Phase 1)
* **Decision:** Ship jQuery 3.7.1 with jquery-validation 1.21 and jquery-validation-unobtrusive 4.0.
* **Reason:** The unobtrusive adapter used by ASP.NET Core forms is tested against jQuery 3.x;
  ARCHITECTURE §2 allowed the 3.7 fallback for this case.
* **Consequences:** Revisit when the unobtrusive library supports jQuery 4.

### ADR-029: Free plan includes 1 bookable resource and 1 staff member

* **Status:** Accepted (confirmed by Tim, 20 Dec 2026; was open question P2/Q2)
* **Decision:** See PRICING §3.
* **Reason:** Gives resource-based industries a meaningful free option.
* **Consequences:** Enforced by the entitlement resolver in Phase 9.

### ADR-030: Request localisation runs after authentication

* **Status:** Accepted (Phase 1)
* **Decision:** Middleware order is routing, rate limiting, authentication, request localisation,
  tenant context, authorisation. Culture providers: the signed-in user's saved language, then the
  culture cookie, then the browser's Accept-Language.
* **Reason:** Found by the Phase 1 browser tests: with localisation first, a user signing in on a
  new device saw the browser's language instead of their saved one.
* **Consequences:** Anonymous pages still localise from the cookie or browser.

### ADR-031: Templates stored relationally, with the original JSON kept for export

* **Status:** Accepted (Phase 2)
* **Decision:** `KB_SP_TemplateVersion_Import` shreds a template file with `OPENJSON` into
  `KB_DiaryTemplateVersions` and its child tables; the original text and its SHA-256 hash are kept in
  `SourceJson`/`SourceHash`. The runtime reads only the relational rows (`KB_SP_TemplateVersion_Get`);
  `SourceJson` is used for export and for validating a business's overrides. Platform templates live in
  `database/seed/templates/<code>.v<version>.json` and are published by the migration runner.
* **Reason:** Relational rows can be joined (fields copied to a business, terms, statuses); the original
  JSON gives an exact export and a cheap "has this file changed?" check.
* **Consequences:** Published versions are immutable twice over: the procedures refuse (50410) and
  `KB_TR_*_Immutable` triggers refuse direct changes, even by an administrator. A changed template needs
  a new version number; businesses stay pinned to the version they chose.

### ADR-032: Template validation with strict C# types, not a JSON Schema library

* **Status:** Accepted (Phase 2)
* **Decision:** `TemplateValidator` deserialises into strict DTOs (unknown and duplicate properties
  refused, nullability respected, enums as strings) and then applies the cross-field rules of
  TEMPLATE_SCHEMA §4, each with a stable code and JSON path.
* **Reason:** Most rules are cross-field (capability dependencies, references, terminology for enabled
  capabilities), which JSON Schema cannot express; no extra dependency; one test per rule.
* **Consequences:** The C# types are the schema. A future Template Designer shows the codes next to
  fields.

### ADR-033: Business overrides and terms in their own tables

* **Status:** Accepted (Phase 2)
* **Decision:** `KB_TenantTemplateOverrides` (path → JSON value) and `KB_TenantTerminology` hold a
  business's changes; the template version is never copied or changed. An override is accepted only if
  the pinned template lists the path as overridable and the template with every override applied still
  passes the validator. The resolver ignores (and logs) a stored override the pinned version no longer
  allows. Terms resolve business → industry → template → platform resources, in the requested culture,
  then in the default culture.
* **Reason:** Keeps published templates immutable and makes each business's differences visible and
  auditable.
* **Consequences:** Resolved configuration is cached per business for 60 seconds and evicted on change
  on the server that made it; another server may show the old value for up to a minute.

### ADR-034: Management screens driven by capabilities, not industries

* **Status:** Accepted (Phase 3)
* **Decision:** `ManagementFeatures` is derived only from the resolved configuration (capabilities, their
  parameters and the template's resource types). Screens show or hide staff, resources, group capacity,
  buffers, time-based pricing, service recipients and customer addresses from it, and all labels come
  from terminology. No code reads an industry or template code.
* **Reason:** The core test in CLAUDE.md: a new industry must work through configuration alone. A salon
  and a driving instructor use the same controllers and views (tested end to end).
* **Consequences:** A new kind of field or screen needs a capability, not an `if` on the industry.

### ADR-035: Customer communication preferences as columns

* **Status:** Accepted (Phase 3)
* **Decision:** SMS and email reminder preferences live on `KB_Customers`, with `PreferencesUpdatedUtc`.
* **Reason:** They are one-to-one with the customer and always read together; a separate table added a
  join and a write for no benefit. Marketing consent stays out until it is needed.

### ADR-036: Local dates for location closures, UTC for time off and resource closures

* **Status:** Accepted (Phase 3)
* **Decision:** Location closures store local dates. Staff time off and resource closures store UTC
  instants; screens take local date and time in the business's time zone and convert with
  `ManagementRules.ToUtc`. Weekly hours are local times.
* **Reason:** A bank holiday is a calendar day; a staff member's afternoon off is an instant range that
  the availability engine (Phase 5) compares with UTC appointments. Conversion handles clock changes.

### ADR-037: Customer history from the audit log

* **Status:** Accepted (Phase 3)
* **Decision:** Every customer write is audited, and the customer page lists that audit trail
  (`KB_SP_Customer_History`). Appointment history joins in when appointments exist.
* **Reason:** Real data from day one without a second history table.

### ADR-038: Onboarding wizard is resumable and never forces a redirect

* **Status:** Accepted (Phase 3)
* **Decision:** The wizard covers spec §17 steps 3–9 (industry, business details, location, staff,
  services, rules, review). The furthest step reached is stored and only moves forward; the dashboard
  shows a "continue setting up" card. Template defaults fill each step. Nothing redirects users into the
  wizard; every step's data can also be edited in the normal screens.
* **Reason:** Owners often want to look around first, and invited staff should never see the wizard.

### ADR-039: Minimum SQL Server version is 2019, at compatibility level 130 or above

* **Status:** Accepted (Phase 3)
* **Decision:** Scripts avoid features newer than SQL Server 2019 and compatibility level 130. The
  override check in `0003` validates a single JSON value with `ISJSON(N'{"v":' + ValueJson + N'}')`
  instead of the two-argument `ISJSON` (SQL Server 2022, level 160).
* **Reason:** Tim's development server is SQL Server 2019. SQL Server 2017 cannot be supported because
  the database uses a UTF-8 collation.
* **Consequences:** Tim's server is 2019 RTM; later cumulative updates fixed UTF-8 collation bugs, so
  applying the latest CU is recommended.

### ADR-040: The engine plans from a configuration of flags, with one planner for booking and availability

* **Status:** Accepted (Phase 4)
* **Decision:** `IBookingConfigurationProvider` turns the resolved configuration (template, overrides,
  subscription filter) into a `BookingConfiguration` record of flags and numbers. `BookingPlanner` loads the
  services, resources and calendars once (`KB_SP_Availability_GetContext`, one round trip), then `PlanAt` builds
  requirements, allocates staff and resources, checks hours and prices the booking in memory. Creating, moving and
  finding free times all call `PlanAt`, so a free time shown is one the engine will accept. Business rules fail with
  `DomainValidationException` reason codes (`Booking.*`).
* **Reason:** One code path for every behaviour; tests can give the engine any configuration without a template.
* **Consequences:** Availability is advisory; `KB_SP_Appointment_CheckConflicts` is authoritative (ADR-042).

### ADR-041: Requirement offsets, and one staff team per booking

* **Status:** Accepted (Phase 4)
* **Decision:** A service requirement can hold its staff or resource from `OffsetMinutes` after the service
  starts, for `DurationMinutes` (null = to the end). The same staff member (or team, when a requirement asks
  for more than one) serves every staff requirement of a booking. Services on one booking run one after another.
  Preparation and clean-up widen the blocked time of the first and last part of each service; travel widens
  staff blocks on both sides.
* **Reason:** Processing time (for example a colour developing) frees the stylist without industry code, and
  the customer keeps one person.
* **Consequences:** `KB_TT_ServiceRequirement` was recreated with the two columns (migration 0005 drops and the
  runner recreates the two procedures that use it). The service screen keeps existing offsets when it saves;
  there is no screen to edit offsets yet.

### ADR-042: One conflict-check procedure; exclusive owners and pooled resources

* **Status:** Accepted (Phase 4)
* **Decision:** `KB_SP_Appointment_CheckConflicts` locks the staff rows, then the resource rows
  (`UPDLOCK, ROWLOCK, HOLDLOCK`, key order), and counts overlapping active allocations whose hold has not
  expired, ignoring the appointment being changed. Staff and resources of a type that is not pooled hold one
  booking at a time (their capacity is the number of people a space holds). Pooled resources hold up to their
  capacity in units at any moment. The create, update and status procedures call it inside their transaction.
  Overlap scans are bounded by a 48-hour maximum block. Errors: 51001 `Staff.<id>` / `Resource.<id>`, 51002.
* **Reason:** Spec §15 concurrency: two requests can never both take the same capacity. The integration tests
  send 20 identical plans straight to the procedure at once: exactly one succeeds (three for a pool of three).
* **Consequences:** `BookingRules.AllowDoubleBookingByStaff` lets staff-made bookings overlap a staff member;
  resources are always checked.

### ADR-043: Temporary reservations are an appointment status

* **Status:** Accepted (Phase 4)
* **Decision:** A reservation is an appointment in status `Reserved` with `HoldExpiresUtc` (15 minutes by
  default); its allocations carry the same expiry and stop counting the moment it passes. Confirming
  (`ChangeStatus` to the public initial status) after expiry re-checks the allocations and fails with 51004
  if they were taken. `KB_SP_Appointment_ReleaseExpiredHolds` cancels expired reservations in batches. The
  separate `ConfirmReservation`/`ReleaseReservation` procedures in DATABASE §7 are not needed: the service
  methods `ConfirmReservationAsync` and `ReleaseReservationAsync` use the status procedure.
* **Reason:** One status machine, one history, one outbox event stream.

### ADR-044: Prices are calculated on the server from the most specific rate

* **Status:** Accepted (Phase 4)
* **Decision:** For each service on a booking the rate is the resource's own price for that service
  (`KB_ServiceResources.PriceOverride`), else the staff member's (`KB_StaffServices.PriceOverride`), else the
  service price. `PerHour` charges the rate per unit (`TimeBasedPricing.unitMinutes`, 60 by default), in whole
  units when `roundUp` is set. Deposits follow `Deposits.defaultMode` and never exceed the price. When a service
  has rows in `KB_ServiceResources`, only those resources can be used for it. Prices and durations are copied
  to `KB_AppointmentServices` at booking time.
* **Reason:** Spec §18 and §24: never trust browser prices. Rehearsal rooms and studios need a rate per room.

### ADR-045: Clock-change rules for local times

* **Status:** Accepted (Phase 4)
* **Decision:** `BookingClock.ToUtc` moves a local time skipped by the spring clock change to the first valid
  instant after the gap, and reads a local time that happens twice in autumn as the first (summer-time)
  occurrence. Working hours, opening hours and closures are applied in the location's time zone (the business's
  when there is no location). Working time of consecutive days joins up, so appointments can cross midnight.
* **Reason:** ARCHITECTURE §7.8. Tested for London and Paris in both directions.

### ADR-046: The booking engine is frozen

* **Status:** Accepted (Phase 4)
* **Decision:** After the review in [ENGINE_FREEZE_REVIEW.md](ENGINE_FREEZE_REVIEW.md), changes to
  `Booker.Application.Booking`, `Booker.Domain.Booking`, the appointment procedures and tables follow spec §42:
  an ADR, generic tests, `EngineFreezeReviewTests` still passing for every category, and a review of each
  modified file.
* **Reason:** New industries must be added by configuration only (CLAUDE.md core architectural test).

### ADR-047: Diary column moves go through the engine's reschedule

* **Status:** Accepted (Phase 5). Engine change under ADR-046.
* **Decision:** Dragging an appointment to another staff or resource column calls `RescheduleAsync` with the
  new owner in place of the old one (new optional `staffIds` / `resourceIds` parameters). The engine plans it
  exactly like a new booking: qualification, hours, time off, conflicts and the row version are all checked
  again, and the procedure's conflict check stays authoritative.
* **Reason:** Spec §14 ("drag between staff where permitted") without a second move path. "Where permitted"
  is whatever the engine allows for that business's configuration.
* **Alternatives:** `UpdateAsync` with a rebuilt request. Rejected: it replaces attendees, which would rewrite
  their booking history on every drag.

### ADR-048: The diary works in local wall-clock time; the browser never converts time zones

* **Status:** Accepted (Phase 5)
* **Decision:** The diary feed sends every time as `yyyy-MM-ddTHH:mm` in the diary location's time zone, with
  shading as minutes after local midnight. Moves send back a local date and time, which the server converts
  with `BookingClock` (ADR-045). The JavaScript does its date arithmetic on plain dates, so the browser's own time
  zone and clock changes cannot move anything. When the browser is in another zone the diary says which zone it
  shows (ARCHITECTURE §7.8).
* **Reason:** One set of clock-change rules, in one place, tested in .NET.

### ADR-049: One generic diary module, driven by a configuration object

* **Status:** Accepted (Phase 5)
* **Decision:** `/app/diary` renders one page and one ES module (`wwwroot/js/modules/diary/`). The page
  embeds a `DiaryClientConfig` built from the resolved configuration: column type and the column types the
  business can switch between, slot size, visible hours, default and phone views, terms, statuses and
  transitions, buffers, variable durations, locations and services. The editor's fields come from the same
  configuration and the business's appointment fields. An architecture test keeps industry and template names
  out of the diary code and forbids a second diary module.
* **Reason:** Phase 5 acceptance: switching template changes diary presentation without duplicating diary
  code. Shown by tests with the salon template (stylist columns) and a rehearsal-rooms template (room columns,
  30-minute slots, buffers, variable lengths, band-name field).

### ADR-050: Diary tests: Node's built-in runner for layout maths, axe in Playwright

* **Status:** Accepted (Phase 5)
* **Decision:** The diary's layout maths (`layout.js`: dates, weeks, months, lanes, snapping, midnight
  splitting, shading) is pure and tested with `node --test tests/js/*.test.mjs`, with no npm packages. A unit test
  runs the same command so `dotnet test` covers it (skipped, visibly, without Node). Accessibility is checked in
  the end-to-end tests with `Deque.AxeCore.Playwright` (WCAG 2.2 AA rules; serious and critical findings fail).
* **Reason:** Spec testing requirements for Phase 5 without adding a JavaScript build chain.

### ADR-051: Recurring series are rules in local time with occurrences booked one by one

* **Status:** Accepted (Phase 6)
* **Decision:** A series is a `RecurrencePattern` (Domain: frequency, interval, weekday mask, day of month,
  local start date and time, end date or count) stored in `KB_AppointmentRecurrenceRules` with its time zone.
  Each occurrence is an ordinary appointment, booked through `AppointmentBookingService.CreateAsync` from the
  first appointment (the template) in its own transaction and attached to the rule by local date (unique per
  rule). Each local date is converted to UTC on its own, so 18:00 stays 18:00 across clock changes. A date that
  cannot be booked is recorded as a `Conflict` exception with the engine's reason; staff can skip it or book it
  at another time. Fortnightly is weekly with the interval doubled; monthly passes over months without the day
  (RFC 5545). The count defaults to the business's `maxOccurrences`; at most 52 are created per run, up to
  `horizonWeeks` ahead. A term (`SchedulePeriods`) ends a series at its last day and must contain its start.
  With `Recurrence` off, nothing new is created and existing series are not extended.
* **Reason:** ARCHITECTURE §7.9: one conflict check, bounded generation, no special recurrence path in the engine.

### ADR-052: "This and following" splits the series

* **Status:** Accepted (Phase 6)
* **Decision:** Changing this and following moves this occurrence, ends the old rule the day before, creates a
  new rule (parent = old rule, template = this appointment, remaining count, weekday moved with the day),
  cancels the later occurrences of the old rule (reason `Series.Changed`) and creates the new ones. "Cancel this
  and following" ends the rule and cancels this and the later occurrences. Dragging in the diary still moves one
  occurrence only.
* **Reason:** History stays intact (old occurrences keep their rule) and each part is a plain rule.
* **Limitation:** the move and the split are one transaction, but creating the new occurrences runs after it, one
  transaction each, like any materialisation.

### ADR-053: Booking housekeeping runs in the web host; job-made occurrences use the Recurrence source

* **Status:** Accepted (Phase 6)
* **Decision:** `BookingMaintenanceService` releases expired payment holds (never scheduled before), expires
  waiting-list offers and passes them on, and extends due series (`KB_SP_RecurrenceRule_ListDue`). The web
  host runs it with `BookingMaintenanceWorker` (a `BackgroundService`) every `Booker:Jobs:IntervalMinutes`
  (default 5); tests set `Booker:Jobs:Enabled=false`. Occurrences created with no member acting use
  `BookingSource.Recurrence`: `KB_SP_Appointment_Create` accepts it without a member (audited as `System`), and
  `BookingSource.IsStaffLike()` gives it staff allowances (durations, fields, places) because it repeats what
  staff booked. A customer's own series stays `Public`.
* **Reason:** No separate job host exists yet (Phase 15 may move it); every step is idempotent and bounded, so
  several web instances running it at once is safe (unique occurrence index, status-guarded updates).

### ADR-054: Waiting lists: entries for a session or for a service and time; offers don't hold places

* **Status:** Accepted (Phase 6)
* **Decision:** An entry waits either for places on one session (joining is refused with
  `WaitingList.PlacesAvailable` while places are free) or for a service in a preferred window.
  `KB_SP_WaitingList_Offer` offers free places on a session in joining order, or, for a cancelled appointment,
  closes that session's entries and offers its time to the first matching service entry. With `autoOffer`, the
  `WaitingListOfferGuard` makes the offer in the same transaction as the cancellation or removal; otherwise
  staff offer from the editor. An offer expires after `offerExpiryMinutes`; the job marks it `Expired` and offers to the
  next. Accepting books through the engine (so it can still fail if someone else booked first) and closes the
  entry; an expired offer cannot be accepted.
* **Reason:** Holding places for an offer would need a second kind of hold in the engine; the engine's own
  checks already make acceptance safe. Notifications (email/SMS) of offers come with Phase 12.

### ADR-055: Session packages: sold in person, redeemed per attendee under a row lock, returned by a guard

* **Status:** Accepted (Phase 6)
* **Decision:** A service package is a number of sessions of one service. Selling records a customer package
  (payment taken in person; Stripe comes in Phase 10). Redeeming pays for an attendee's places:
  `KB_SP_CustomerPackage_Redeem` locks the package row (`UPDLOCK, HOLDLOCK`), checks owner, service, expiry and
  balance (`Packages.NoSessionsLeft`), and marks the attendee. `PackageReturnGuard` gives the sessions back when
  the appointment is cancelled or the attendee removed, whatever the current configuration. Online redemption
  needs `allowPackageRedemptionOnline`.
* **Reason:** Exactly-once balance under concurrency is enforced by the database (10 parallel redemptions of a
  5-session package: exactly 5 succeed, integration test).

### ADR-056: Phase 6 engine changes under freeze control

* **Status:** Accepted (Phase 6)
* **Decision:** Four generic engine changes, recorded in the ENGINE_FREEZE_REVIEW change log: services side by
  side (`MultipleServices.sequential`), service-area matching in the planner, resource combinations
  (`ResourceAllocation.allowCombinations`, new parameter, default off), and command guards on status changes and
  attendee removal. Parallel services are served by the same staff team as back-to-back services.
* **Reason:** Each is driven only by capability parameters and data (postcodes, combinations), so a new industry
  still needs configuration only. `EngineFreezeReviewTests` pass unchanged.

### ADR-057: Set-up screens exist only while their capability is on

* **Status:** Accepted (Phase 6)
* **Decision:** Packages (`/app/packages`, Services.Manage; selling on the customer page, Customers.Manage),
  service areas (`/app/service-areas`, Staff.Manage), terms and seasons (`/app/schedule-periods`,
  Business.Manage) and resource combinations (`/app/resource-combinations`, Resources.Manage) answer 404 and have
  no navigation link when their capability is off. The diary editor's parts (repeat, scope, extra services,
  package, attendees, waiting list, links) are driven by the diary configuration in the same way.
* **Reason:** Acceptance: each capability can be enabled or disabled through configuration; web tests cover
  both a business with the capabilities (private tutors) and one without.

### ADR-058: The industry catalogue is configuration only

* **Status:** Accepted (Phase 7)
* **Decision:** Phase 7 adds ten templates, 51 industries and their texts as seed data, and nothing else to the
  engine, the procedures or the schema. One template per business category; every industry of a category points
  at it. Industry ids are category × 100 + n.
* **Reason:** This is the core architectural test (CLAUDE.md): a new industry must be addable through
  configuration alone. `IndustryCatalogueTests` books every default service of one industry per template
  through the same engine; the diff shows no engine file changed.

### ADR-059: Templates use only generic, administrative fields

* **Status:** Accepted (Phase 7)
* **Decision:** Template fields hold booking and contact information (referral source, insurer, meeting format,
  access notes, measurements, preferences). No template stores diagnoses, treatment records, prescriptions or
  other clinical content, and `health.clinical` is not marketed as clinical software (spec §12). Where a
  category spans several kinds of recipient (vets, garages and computer repairers), the template uses a neutral
  recipient type (`Patient`, `Item`) and the business renames it through terminology.
* **Reason:** Spec §12 limits; one template per category keeps the catalogue maintainable while terminology
  overrides give each business its own words.

### ADR-060: The public industries page is built from the catalogue

* **Status:** Accepted (Phase 7)
* **Decision:** `/industries` lists each category that has a published template, with its industries, a
  description (`Category.<Code>.Description` platform text), the capabilities its template enables (one string
  per capability, `Industries.Feature.<Capability>`) and the template's own words for appointments, customers
  and staff. The page has no industry-specific markup or code.
* **Reason:** Adding an industry or template updates the marketing page automatically, and the architecture
  tests that forbid industry codes in `src` still apply to it.

### ADR-061: Public booking runs on the same engine, with every choice checked again

* **Status:** Accepted (Phase 8)
* **Decision:** `/book/{slug}` is served by one generic `PublicBookingController` and `PublicBookingService`.
  The steps come from the template's `publicBooking.steps` (`Date` and `DateTime` both mean the time step);
  the service step is always first, a time step is always present, a staff step is added when the business
  does not allow "any staff", and the details and review steps always come last. A step with one possible
  answer is answered automatically, and a step that does not apply to the chosen service is skipped. Every
  choice travels in the URL or form as a public id (ADR-012) and is checked again against the business's own
  catalogue on every request. On review and on confirmation the time is found again through
  `AvailabilityService` (an exact start match) and the price comes from the engine; nothing priced or timed by
  the browser is used. The booking is created by `AppointmentBookingService.CreateAsync` (or
  `AddAttendeeAsync` for a group session) with `BookingSource.Public`, so the public initial status, booking
  notice, maximum advance, staff availability, resource capacity, opening hours, service areas and field rules
  apply exactly as in the diary.
* **Reason:** Spec §18 and the Phase 8 acceptance: one backend for every industry, and prices and
  availability recalculated server-side on confirmation.

### ADR-062: Availability can be searched before the customer is known (engine change)

* **Status:** Accepted (Phase 8)
* **Decision:** `AvailabilityService.FindSlotsAsync` with no attendees is a *probe*: `BookingPlanner.PrepareAsync`
  (new `probe` argument) does not require a customer (`BookingRulesService.Capacity`), an address
  (`Booking.AddressRequired`) or field answers. Fields are still validated when values are given. The booking
  itself is never prepared as a probe, so all of these are checked when the customer confirms.
* **Reason:** A customer chooses a time before giving their details. The change is generic (it names no
  industry, template or capability) and only relaxes checks for a search that books nothing. Staff searches
  with no customer now also return times instead of `Booking.CustomerRequired`.
* **Limitation:** For a business with service areas, the times shown before the address is known are not
  limited to the staff who cover it; an address outside every area, or a time no covering staff member can
  make, is refused on confirmation (`Booking.OutsideServiceArea`, or the time is offered again).
* **Checks:** unit test (`A_probe_for_times_needs_no_customer_but_keeps_every_other_capacity_rule`);
  `PublicBookingTests` find times with no customer for one industry of each of the 12 templates;
  `EngineFreezeReviewTests` and all engine tests unchanged and passing; ENGINE_FREEZE_REVIEW change log.

### ADR-063: Paid online bookings are refused until online payment exists

* **Status:** Accepted (Phase 8)
* **Decision:** When the business's deposit rules give a deposit above zero, the review page says that the
  booking cannot be paid online yet and offers no confirm button, and `BookAsync` refuses it
  (`PublicBooking.PaymentUnavailable`). Free and unpaid bookings go ahead. The temporary reservation (`Reserved`
  with `HoldExpiresUtc`, ADR-043 and ARCHITECTURE §7.10) already exists in the engine and will be used by the
  Stripe Checkout flow in Phase 10.
* **Reason:** A deposit must never be skipped silently; until Stripe is wired (Phase 10) the safe behaviour is to
  refuse. Templates with deposits default to none (ADR-058 notes).

### ADR-064: Customers are matched by email without revealing anything

* **Status:** Accepted (Phase 8)
* **Decision:** `KB_SP_Customer_SavePublic` finds the business's non-archived customer with the email (case
  insensitive, under `UPDLOCK, HOLDLOCK`) or adds one, and adds the address and recipient given. It never changes
  an existing customer's name, contact details or preferences, and the page shows nothing of the stored record.
  Recipients and the addresses created online have no creating user (`KB_ServiceRecipients.CreatedByUserId` is
  now nullable, migration 0007), and the audit log records the actor kind `Public`.
* **Reason:** Returning customers keep one history, while a visitor who types someone else's email learns
  nothing and changes nothing. A customer row can be left without bookings when the booking itself is then
  refused; it is harmless and the business can archive it.

### ADR-065: The manage link is a signed token, not a stored secret

* **Status:** Accepted (Phase 8)
* **Decision:** After booking, the customer is sent to `/book/{slug}/booking/{token}`, where the token is the
  business id, appointment id and customer id protected with ASP.NET Core Data Protection (purpose
  `Booker.PublicBooking.Manage.v1`). The page shows the booking, its status and the time by which it can be
  cancelled; cancelling is allowed only before the start minus the business's cancellation notice. A group
  place is given back (`RemoveAttendeeAsync`); a booking that is the customer's alone is cancelled
  (`CancelledByCustomer`). A forged token, or a token used on another business's slug, is a 404.
* **Reason:** No new table or stored secret, and the ids never appear in clear. The key ring must be shared
  and persisted in production (Phase 15) so that links survive restarts; sending the link by email comes with
  notifications (Phase 12).

### ADR-066: Anti-spam on the public booking page

* **Status:** Accepted (Phase 8)
* **Decision:** Per-address fixed-window rate limits: `public-booking-read` (120 requests a minute) on every
  page and `public-booking-write` (20 a minute) on review, confirm and cancel, configurable under
  `RateLimiting:`. The details form carries a hidden honeypot field and a protected issue time; a form with the
  honeypot filled, a missing or forged issue time, or one sent less than
  `Booker:PublicBooking:MinimumSecondsToSubmit` (3) seconds or more than four hours after it was shown is
  refused with a neutral message. All forms carry antiforgery tokens. The pages are `noindex`.
* **Reason:** Spec §18 and §33 without a third-party CAPTCHA (privacy and accessibility); a CAPTCHA can be added
  later behind the same check if abuse is seen.

### ADR-067: Entitlements are data, resolved in SQL, and the staff, location and resource limits are enforced in the procedures

* **Status:** Accepted (Phase 9)
* **Decision:** Plans, prices, features and plan values are seed data (`007_SubscriptionPlans.sql`); a
  business's current plan and its effective values come from two inline functions
  (`KB_FN_TenantCurrentPlan`, `KB_FN_TenantEntitlements`), where an unexpired override wins over the plan.
  `KB_SP_SubscriptionLimit_Ensure` locks the tenant row (`UPDLOCK, HOLDLOCK`), counts active bookable staff,
  active locations or active bookable resources (`KB_FN_TenantLimitUsage`) and raises 52001 with the feature key
  when one more would pass the limit. It is called inside `KB_SP_Staff_Create/Update`,
  `KB_SP_Location_Create/Update` and `KB_SP_Resource_Create/Update` whenever a record would start to count.
  52001 is translated to `DomainValidationException("Subscription.LimitReached.<FeatureKey>")`, so every screen
  shows a localised reason through the existing `TryHandle` path. New businesses get the default plan
  (`IsDefaultForNewTenants`, Free) in `KB_SP_Tenant_Create`; a business with no current row falls back to it.
* **Reason:** Spec §22 asks for server-side enforcement that no client or new caller can skip. Putting the check
  in the procedures covers the management screens, onboarding and any later API with one rule, and the tenant
  lock makes parallel additions safe (tested: five staff added at once against a limit of one, exactly one
  succeeds). `ISubscriptionEntitlementService` takes the tenant id explicitly (unlike the ARCHITECTURE §9.2
  sketch) because it is also used outside a request (guards, jobs).

### ADR-068: The monthly appointment allowance counts new appointment records once, inside the booking transaction

* **Status:** Accepted (Phase 9)
* **Decision:** `MonthlyAppointmentQuotaGuard` (an `IBookingCommandGuard`) calls
  `KB_SP_SubscriptionUsage_Consume` in the engine's unit of work before the appointment is written. It counts a
  created appointment that is not a payment reservation, and a reservation when it is confirmed. Reschedules,
  edits, cancellations, attendees joining a group session and released reservations never count, and nothing is
  given back on cancellation. The month is the calendar month in the business's time zone
  (`PeriodStartLocalDate`). A reservation can be held when the month is full, but its confirmation is refused.
* **Reason:** PRICING §4 ("appointments created per month"). Consuming in the same transaction makes the limit
  atomic and a refused booking consumes nothing (tested: 60 simultaneous bookings against 50, exactly 50 succeed
  and the counter reads 50).

### ADR-069: `BookingCommandContext.FromStatusCode` (engine change)

* **Status:** Accepted (Phase 9)
* **Decision:** `AppointmentBookingService.SetStatusAsync` passes the appointment's status before the change in
  a new optional `FromStatusCode` on `BookingCommandContext`. Nothing else in the engine changes.
* **Reason:** A guard has to tell a confirmed reservation (Reserved → Confirmed) from any other status change.
  The property is generic (any guard may use it), says nothing about plans, and is null for every other
  operation. Recorded in ENGINE_FREEZE_REVIEW.

### ADR-070: Capability filtering by entitlement, with one resource exception

* **Status:** Accepted (Phase 9)
* **Decision:** `EntitlementCapabilityFilter` replaces `AllowAllCapabilitiesFilter` in the configuration
  resolver. A capability stays on only when every feature `KB_CapabilityFeatureRequirements` lists for it is
  enabled. One exception (PRICING §3, ADR-029): `ResourceAllocation` stays on without `ResourceScheduling` when
  staff are not required for every booking, so a business whose diary column is a room or a court can still use
  the free plan; the number of bookable resources is then limited separately. Changing a plan or override evicts
  both the entitlement and resolver caches.
* **Reason:** The engine sees "recurrence off", never "Free plan"; templates stay industry configuration, plans
  stay commercial configuration, and the two meet only in this filter.

### ADR-071: Downgrades keep all data; the first staff and resources in sort order stay bookable

* **Status:** Accepted (Phase 9, chosen by the product owner)
* **Decision:** After a plan change or override, `KB_SP_SubscriptionLimit_Remediate` keeps the first N active
  bookable staff and resources (by sort order, then id) and makes the rest not bookable, writing an audit entry
  for each (`Staff.MadeUnbookableByPlan`, `Resource.MadeUnbookableByPlan`) and a `LimitsApplied` event. Nothing is
  deleted or archived; existing appointments stay. Extra locations are left open but no new one can be added. The
  owner can swap who is bookable: making someone not bookable frees a place for another. The dashboard, plan page
  and affected lists show what is over the limit.
* **Reason:** Spec §22 and PRICING §5: data is never lost, and the business keeps working on the lower plan
  without being blocked. Blocking all new bookings until fixed was rejected as too harsh for a self-serve
  downgrade.

### ADR-072: Grace periods and cancellations change the plan without a write

* **Status:** Accepted (Phase 9)
* **Decision:** A current subscription counts while it is `Active`, `Trialing`, `PastDue`, or `GracePeriod` with
  `GraceEndsUtc` in the future; otherwise the business falls back to the default plan. The entitlement cache
  expires no later than the end of a grace period.
* **Reason:** Losing paid features at the end of a grace period must not depend on a job running. Known
  limitation: remediation (ADR-071) runs on the next plan change; Phase 10's webhook handling and jobs will also
  run it when a grace period ends.

### ADR-073: Plan-dependent screens

* **Status:** Accepted (Phase 9)
* **Decision:** A public `/pricing` page (monthly or annual, GBP by default, from `KB_SP_SubscriptionPlan_ListPublic`)
  and an owner-only `/app/plan` page (current plan, status, usage bars, included features) are added. Without
  `AllDiaryViews` the diary offers only day and week views and the feed refuses ranges over seven days (403).
  Without `PublicOnlineBooking` the business's public booking page is a 404. Upgrade prompts link to the pricing
  page; online checkout arrives with Stripe in Phase 10, and the plan page says so.
* **Reason:** Spec §21–§22: prices and limits visible before sign-up, and usage visible to the owner, all driven by
  data so plans can change without code.

### ADR-074: A webhook inbox of identities, not payloads, with a signalled worker

* **Status:** Accepted (Phase 10)
* **Decision:** Each endpoint verifies the signature with its own secret and a five-minute tolerance, then stores
  only the event's identity (id, type, account, object type and id, created time) in `KB_StripeWebhookEvents`,
  unique on the Stripe event id. A hosted worker is signalled at once and also wakes every minute; it claims
  events with a lease, re-fetches the object from Stripe (ADR-016) and applies it through idempotent procedures
  keyed on Stripe ids. Failures retry with exponential backoff (capped at six hours) and are `Dead` after eight
  attempts, for the Phase 13 admin area. Events Booker does not use are marked `Ignored`.
* **Reason:** Spec §23 idempotency and out-of-order tolerance, and nothing personal kept from a payload Booker
  never needs.
* **Consequences:** One Stripe read per relevant event. Duplicates are acknowledged and do nothing.

### ADR-075: Subscription sync from Stripe's current state

* **Status:** Accepted (Phase 10)
* **Decision:** `active`/`trialing` are paid; `past_due` is a `GracePeriod` of `Stripe:GraceDays` (default 14)
  that keeps its first end date; `incomplete` is kept but never replaces a live subscription; everything else
  ends the subscription and the business falls back (ADR-072). The row for a Stripe subscription id is updated in
  place; a new subscription becomes current unless it is not live while a live one exists, so an old
  subscription's deletion arriving after its replacement changes nothing. When the effective plan changes,
  entitlements are evicted and downgrade remediation (ADR-071) runs. New subscriptions start in Checkout;
  upgrades, downgrades, interval changes and cancellation happen in the Customer Portal.
* **Reason:** Spec §23: never activate from the redirect; handle duplicate and out-of-order events; downgrades
  never delete data.

### ADR-076: Stripe price ids come from configuration

* **Status:** Accepted (Phase 10)
* **Decision:** `Stripe:Prices` lists plan, currency, interval, price id and product id per environment. At
  start-up they are linked to `KB_SubscriptionPlanPrices`; a price id already linked keeps mapping to its plan
  even after it becomes legacy. Only public, non-legacy, priced rows with a Stripe price id can be bought.
* **Reason:** Test and live mode have different ids; keeping them out of migrations lets each environment
  configure its own and keeps historical prices for existing subscribers.

### ADR-077: Standard connected accounts; the deposit policy stays in the template

* **Status:** Accepted (Phase 10)
* **Decision:** Businesses connect a Standard account through Stripe's hosted onboarding; payments are offered
  only while charges are enabled and the `card_payments` capability is `active`. The deposit policy is the
  `Deposits` capability (`defaultMode` None/Fixed/Percent/Full, `defaultValue`); the payments page edits it
  through ordinary configuration overrides wherever the template lists those paths as overridable (the
  fittings and studio templates do; salon fixes it at None). No industry is named in code.
* **Alternatives:** A platform-wide rule making deposits overridable for every business. Rejected: it would put
  booking policy outside the template, against the core architectural test.
* **Consequences:** A template that should let businesses take deposits says so in a new template version.

### ADR-078: Paid bookings hold, then confirm only by webhook; late money goes back

* **Status:** Accepted (Phase 10)
* **Decision:** A booking that needs money is created as an engine reservation (15-minute hold), a
  `KB_PaymentCheckouts` row records the server-computed amount, and Checkout runs on the connected account
  (direct charge, application fee from `Stripe:ApplicationFeeBasisPoints`, default 0). Only
  `checkout.session.completed` (re-fetched) records the payment and confirms. Because Stripe sessions last at
  least 30 minutes, the worker expires the session of any checkout whose hold has ended; the customer's cancel
  return expires it at once. A payment that still arrives for a released hold, or whose confirmation is refused
  (for example by a plan limit), is refunded in full automatically and the return page says so. Group-session
  payments are not offered yet (the page says payment is unavailable).
* **Reason:** Spec §24 steps 1–8 and "paid bookings do not confirm without verified payment".
* **Consequences:** The engine is unchanged: payments drive it through `CreateAsync(AsReservation)`,
  `ConfirmReservationAsync` and `ReleaseReservationAsync`.

### ADR-079: Refunds recorded first, settled by Stripe

* **Status:** Accepted (Phase 10)
* **Decision:** A refund row is created under a lock that refuses more than the payment minus pending and
  succeeded refunds, then Stripe is called with an idempotency key from that row. Stripe's answer and later
  `refund.*`/`charge.refund.updated` events update it; refunds made in the business's Stripe dashboard are
  added from those events, resolved to the tenant through the payment intent and the account. Only succeeded
  refunds count towards `RefundedAmount`.
* **Reason:** Spec §24 payment and refund history, with concurrent requests unable to over-refund.

### ADR-080: One wallet per business, created with it; every change is one locking procedure

* **Status:** Accepted (Phase 11)
* **Decision:** `KB_SP_Tenant_Create` creates the business's `KB_SmsWallets` row (migration 0010 backfills
  existing businesses). Each wallet operation (`Reserve`, `Consume`, `Release`, `SettleUsage`, `Adjust`, purchase
  `Complete`, `ApplyRefund`, `ReleaseExpired`) is one procedure that takes `UPDLOCK, ROWLOCK, HOLDLOCK` on the
  wallet row, checks its idempotency key in `KB_SmsCreditTransactions` (`UNIQUE (TenantId, IdempotencyKey)`),
  writes one append-only ledger entry with the balances after it and updates the wallet in the same transaction.
  Same key and payload returns the first result; same key with a different payload is error 53002. Too few
  credits is error 53001. Reservations are keyed by a generic `Reference` (the SMS message in Phase 12) and expire;
  a worker returns expired holds. `KB_SP_SmsWallet_Reconcile` lists wallets whose balances differ from the sum of
  their ledger, the last entry's balances or their active reservations.
* **Reason:** Spec §26 and SMS.md §3: no negative balances, no duplicate credits or debits, no races, no
  cross-tenant transactions.
* **Consequences:** Serialising per wallet is cheap at SMS volumes. The ledger cannot be edited (a trigger raises
  50410); corrections are new entries.

### ADR-081: Consumption takes the estimate; the provider's billed count is settled separately

* **Status:** Accepted (Phase 11)
* **Decision:** `Consume` spends the whole reservation when the provider accepts a message. `SettleUsage` later
  applies the billed segment count: fewer returns the difference (`UsageCorrection`), more takes the extra from the
  available balance, and anything beyond it is recorded as a zero-change `ProviderVarianceAbsorbed` entry. A
  different count for the same message is 53002.
* **Reason:** SMS.md §4.3; the balance never goes negative and the business is never charged beyond what it holds.

### ADR-082: SMS purchases are platform Checkout payments, credited only from the re-fetched paid session

* **Status:** Accepted (Phase 11)
* **Decision:** A purchase row (`Pending`) is created from the package's active price in the business's currency,
  then Stripe Checkout runs in payment mode on the platform account, for the business's existing Stripe customer
  (shared with its subscription), with the package's own Stripe price (from `Sms:Prices` configuration, like plan
  prices) and idempotency key `kb-sms-{tenant}-{purchase}`. Only a verified `checkout.session.completed` or
  `async_payment_succeeded` event, whose session re-fetched from Stripe is `complete` and `paid` with exactly the
  purchase's amount and currency, adds the credits (`purchase:{session}` key). `expired` and
  `async_payment_failed` close the purchase; a payment Stripe confirms later still counts, once. The browser's
  return only shows a waiting page that polls.
* **Reason:** Spec §25 ("all purchases through Stripe Checkout, separate one-time prices per package") and the
  Phase 11 acceptance criterion.

### ADR-083: Refunds of credit purchases remove credits only as far as the balance allows

* **Status:** Accepted (Phase 11)
* **Decision:** `charge.refunded` (platform) fetches the charge and passes its cumulative refunded amount to
  `KB_SP_SmsCreditPurchase_ApplyRefund`. The purchase's share of credits (rounded up) minus what was already
  removed is taken from the available balance; whatever was already used is recorded as `RefundShortfall` for
  review. A total already applied changes nothing. Charges that are not SMS purchases are ignored.
* **Reason:** SMS.md §3.3; the balance never goes negative.

### ADR-084: Quantity discounts are shown from stored prices, not coded

* **Status:** Accepted (Phase 11)
* **Decision:** Packages and prices live in `KB_SmsCreditPackages` and `KB_SmsCreditPackagePrices` (seeded with
  the spec §25 GBP launch prices; visibility, availability, recommendation and order are columns). The page shows
  each package's price per credit and its saving against the dearest per-credit price on offer, rounded down.
  A package without a linked Stripe price is listed but cannot be bought. Editing packages and adjusting wallets
  from a screen arrive with the Phase 13 admin area; until then adjustments are a service method (audited,
  reason required, idempotent).
* **Reason:** Spec §25: "prices are not hard-coded".

### ADR-085: Every SMS kind is off until the business switches it on

* **Status:** Accepted (Phase 12)
* **Decision:** `KB_SmsSettings` is created with every business (and backfilled) with confirmations, reminders,
  reschedules and cancellations all off, reminder rules of 24 h and 2 h, and low-balance thresholds 50, 20 and 0.
  The customer's consent is the existing `SmsReminders` flag.
* **Reason:** Messages cost the business credits; nothing should be spent before the owner chooses to.

### ADR-086: Reminders are planned in the database, keyed by the appointment's start time

* **Status:** Accepted (Phase 12)
* **Decision:** Outbox events queue confirmations, cancellations and "moved" messages and withdraw reminders that no
  longer match. Reminders are planned set-based by `KB_SP_Notification_PlanReminders` for a 48-hour horizon, one
  per rule and attending customer, with the start time in the idempotency key. A reminder is stale, and never
  planned or sent, once less than half its lead time remains; other kinds are stale at the start. The dispatcher
  checks everything again just before sending.
* **Reason:** Spec §27 (persisted, deduplicated, recalculated after changes, no reminder for a cancelled
  appointment) and §28 (no stale sends after a later top-up), with no per-appointment timers to keep in step.

### ADR-087: Credits are held before a message is submitted; a message is never submitted twice

* **Status:** Accepted (Phase 12)
* **Decision:** One `KB_SmsMessages` row per queue item. Credits are reserved before submission, consumed on
  acceptance and released on refusal or a temporary failure (retried with backoff). A message found `Submitting`
  after a crash is failed and its hold returned rather than resubmitted. Billed segments are settled when the
  status is final: Twilio's count, or 0 for `failed` (not charged); `undelivered` is charged and not refunded.
* **Reason:** Spec §26 and SMS.md §4.3; Twilio's message API has no idempotency key, so "maybe sent" must not
  become "sent twice".

### ADR-088: Low-balance warnings by email and on the dashboard, armed per threshold

* **Status:** Accepted (Phase 12)
* **Decision:** Thresholds are evaluated set-based on every worker pass; crossing one or more disarms them and
  queues one email; rising above re-arms. The dashboard shows a warning from the current balance while the
  business uses SMS. Messages not sent for lack of credits trigger at most one email a day.
* **Reason:** Spec §28: no SMS used for alerts, no duplicate warnings, re-armed after top-up.

### ADR-089: Automatic top-up uses a card saved through setup-mode Checkout and credits only from the webhook

* **Status:** Accepted (Phase 12)
* **Decision:** The owner saves a card with Stripe Checkout in setup mode on the platform account and ticks an
  authorisation recorded with its wording version. A database procedure starts at most one automatic purchase per
  business within the month's count and spending limits; it is charged off-session with an idempotency key from
  the purchase. Only `payment_intent.succeeded`, re-fetched and matched to the purchase's amount and currency, adds
  credits. A decline or authentication requirement pauses automatic top-up and emails the owners.
* **Reason:** Spec §29: explicit consent, Stripe off-session payments, never credit before confirmation, no
  duplicate top-ups, limits enforced, can be switched off.

### ADR-090: The SMS provider is chosen by configuration; Twilio over plain HTTP

* **Status:** Accepted (Phase 12)
* **Decision:** `ISmsProvider` in Application; `TwilioSmsProvider` in Infrastructure uses `HttpClient` and Twilio's
  REST API directly (no Twilio SDK), with smart encoding off and signed status callbacks. It is registered when
  `Sms:Twilio:AccountSid` is set; otherwise an in-memory development provider is used.
* **Reason:** Spec §27 (replaceable provider, Twilio first); one small dependency-free adapter is easy to test with
  a scripted handler and keeps credentials out of source control.

### ADR-091: Notification passes can be limited to one business

* **Status:** Accepted (Phase 12)
* **Decision:** The scheduler, planner, low-balance check, queue claim, automatic top-up and status check take an
  optional `@OnlyTenantId`. The worker passes none; tests and support pass one.
* **Reason:** Integration tests run side by side on one database; a pass for one test's business must not take
  another test's outbox events or messages.

### ADR-092: Platform administration is a role-protected area whose changes are audited by the procedures

* **Status:** Accepted (Phase 13)
* **Decision:** `/admin` controllers require the Identity role `PlatformAdministrator`; the business context is not
  used. The role is granted by the migrator (`--grant-platform-admin`), never from a screen. Every administrative
  change is one stored procedure that writes `KB_AuditLogs` in the same transaction with the new actor kind
  `PlatformAdmin` (migration 0012) and before/after values as JSON.
* **Reason:** Spec §32: only platform administrators; sensitive changes must be logged; administrators must not
  silently bypass financial audit. Auditing inside the procedure means no code path can skip it.

### ADR-093: Plan entitlement changes evict every cached entitlement on the server

* **Status:** Accepted (Phase 13)
* **Decision:** Cached entitlement sets share one cancellation token in the memory cache;
  `ISubscriptionEntitlementService.EvictAll()` cancels it after a plan feature is saved. Other servers see the
  change within the five-minute cache lifetime.
* **Reason:** Spec Phase 13 acceptance (administrators change entitlements without code changes) without a
  distributed cache; a five-minute lag across servers is acceptable for configuration.

### ADR-094: Prices are added as new versions, never edited

* **Status:** Accepted (Phase 13)
* **Decision:** `KB_SP_SubscriptionPlanPrice_Add` and `KB_SP_SmsCreditPackagePrice_Add` require a new Stripe price
  id, deactivate the current price (plans mark it legacy) and insert the new one. Stripe price ids are unique.
* **Reason:** Stripe prices are immutable; existing subscribers keep their price; webhooks still map an old price
  back to its plan; the history of what was charged stays exact.

### ADR-095: Start-up configuration only fills missing Stripe price ids

* **Status:** Accepted (Phase 13)
* **Decision:** Both `SetStripeIds` procedures return `Applied = 0` and change nothing when the active price
  already has a different Stripe price id.
* **Reason:** Once administrators manage prices in the database, a restart must not put back the price from
  `Stripe:Prices` or `Sms:Prices`; configuration remains the way to seed a new environment.

### ADR-096: The dashboard is one procedure; utilisation is computed in C#

* **Status:** Accepted (Phase 13)
* **Decision:** `KB_SP_Dashboard_GetSummary` returns counters, lists and the raw availability, time-off and booking
  rows for the business's local day (bounds computed in C# from its IANA time zone). `DashboardService` turns
  weekly local availability into UTC intervals, subtracts breaks and time off and compares booked minutes.
  Utilisation is null, not 0 %, when nobody is scheduled.
* **Reason:** Spec §33 (real data only, proper empty states); SQL Server's `AT TIME ZONE` uses Windows zone names,
  while the business stores IANA ids (ARCHITECTURE §7.8: time-zone conversion stays in C#).


### ADR-097: The new-industry test checks the industry's own commit

* **Status:** Accepted (Phase 14)
* **Decision:** Private Music Rehearsal Rooms is added in a commit of its own containing only the template file and
  the industry seed rows. `NewIndustryAdditionTests` finds that commit in git history (the one that added the
  template file) and fails if any changed path is outside template files, seed scripts and translation resources,
  or is missing from [NEW_INDUSTRY_ACCEPTANCE.md](NEW_INDUSTRY_ACCEPTANCE.md). Tests and documentation for the
  phase are in separate commits. Without git history the test reports itself skipped rather than passing.
  Paths under `tests/` and `docs/` in that commit are not compared, because squash merging folds the phase's tests
  and report into the industry's commit (PR #16 was squashed) and neither changes the product.
* **Reason:** DEVELOPMENT_PLAN Phase 14 asks for an architecture test comparing the changed file list with an
  allow-list; checking the real commit proves the claim instead of restating it.

### ADR-098: More than one template per category

* **Status:** Accepted (Phase 14)
* **Decision:** A category may have several platform templates; each industry still has exactly one default template
  of its own category. Rehearsal rooms get `studio.music-rehearsal` beside `studio.creative`.
* **Reason:** TEMPLATE_SCHEMA §9 defines the rehearsal template separately (its own fields, recurrence and terms),
  and industries already point at their template by id, so the engine and onboarding need no change.

### ADR-099: Account emails over SMTP with MailKit

* **Status:** Accepted (Phase 15)
* **Decision:** `SmtpEmailSender` (MailKit) sends account and business emails when `Email:Smtp:Host` is set; the
  development inbox is used otherwise. Messages carry an `X-KeyBooker-Category` header; only the category is logged.
* **Reason:** Sign-in needs a confirmed email, so production cannot run without a real sender. SMTP works with any
  provider (SES, SendGrid, Microsoft 365, Mailgun) without tying Booker to one vendor's API; MailKit is the
  maintained .NET SMTP client recommended in place of `System.Net.Mail.SmtpClient`.

### ADR-100: The application refuses to start with an unsafe production configuration

* **Status:** Accepted (Phase 15)
* **Decision:** Outside Development, `ProductionReadiness` checks the configuration at start-up. Missing connection
  string, non-https public address, no SMTP, no key ring certificate, or Stripe on without webhook secrets stop the
  start with a message naming each setting; softer problems (sa login, trusted server certificate, no key directory,
  no Stripe or Twilio, `AllowedHosts` *) are logged as warnings. Values are never logged.
* **Reason:** A missing secret is cheapest to find before the first customer request, and naming the setting turns a
  failed deployment into a one-line fix (DEPLOYMENT §4).

### ADR-101: Health probes and a shared key ring

* **Status:** Accepted (Phase 15)
* **Decision:** `/health/live` (process only) and `/health/ready` (database through `KB_SP_Health_Check`). The key
  ring is kept in `DataProtection:KeyDirectory` when set and encrypted with the configured certificate.
* **Reason:** Hosts need separate liveness and readiness signals so a database outage does not restart healthy
  processes. A shared key directory keeps people signed in across new containers and multiple instances.

### ADR-102: Payment and SMS credit reconciliation as a procedure, a job and a page

* **Status:** Accepted (Phase 15)
* **Decision:** `KB_SP_PaymentReconciliation_Check` returns one row per rule broken (paid checkout without payment,
  refund totals, payment status, SMS credits missing, duplicated, unpaid or not refunded, stuck checkouts and
  purchases, invoices paid short, dead webhooks), for one business or the platform. A worker runs it every six hours
  and logs each issue at Critical; `/admin/reconciliation` shows the same list.
* **Reason:** Money and prepaid credits must agree with Stripe and the ledger; a read-only set-based check is cheap,
  cannot change data, and gives operations one place to look.

### ADR-103: Production readiness is proved by sweeps that read the endpoint table

* **Status:** Accepted (Phase 15)
* **Decision:** The tenant isolation sweep and the accessibility/theme/language/phone sweep take their pages from
  the application's own endpoint table, with real record ids, instead of hand-written lists. Volume and concurrency
  are tested with realistic seeded data (35,040 appointments) and 160 simultaneous bookings.
* **Reason:** A page added later is covered automatically; a hand-written list silently goes stale.

### ADR-104: Visual design refresh on the existing token system

* **Status:** Accepted (visual polish after Phase 15)
* **Decision:** Keep Bootstrap and the `--kb-*` token layer (ADR-024) and refine it: the Inter typeface served from
  `wwwroot/lib/inter` (SIL Open Font License, no third-party font host so the CSP stays `font-src 'self'`), a deeper
  indigo-blue accent with a strong variant for text and links, raised and sunken surfaces, three shadow levels,
  larger radii, and consistent buttons, fields, tables, dropdowns and badges. The home page gains a product preview,
  a feature grid, three steps and a call-to-action band; the app, public booking and sign-in pages share a new logo
  mark. Colours stay only in `tokens.css`, every text is a resource in English and French.
* **Reason:** A professional look without a framework change or new runtime dependency; the whole-site sweep
  (axe, both themes, both languages, phone width) proves the refresh kept every page accessible.

### ADR-105: Home page shows the product rather than describing it

* **Status:** Accepted (follow-up to ADR-104)
* **Decision:** The home page uses real screenshots of the diary, dashboard and public booking page, captured from
  a demonstration business by a throwaway browser script, in English and French and in light and dark. Both theme
  images are in the page and CSS on `data-bs-theme` shows one, so the manual theme switch works without script;
  the language picks the file. Example sectors are a fixed marketing list on the page, not engine configuration,
  and link to the industries page, which stays driven by the catalogue. Feature-by-feature detail lives on the
  pricing and industries pages, not the home page.
* **Reason:** Tim asked for more imagery and less detail. Real screenshots are honest and stay in the site's own
  look; WebP keeps them small. Screenshots must be recaptured when the app's look changes noticeably.
