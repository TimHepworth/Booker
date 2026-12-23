# Booker (KeyBooker) Solution Architecture

| | |
|---|---|
| Document status | Phase 0 deliverable, awaiting review |
| Specification | `BOOKER_SPECIFICATION.md` v1.0 (authoritative) |
| Related documents | [DATABASE.md](DATABASE.md), [TEMPLATE_SCHEMA.md](TEMPLATE_SCHEMA.md), [DEVELOPMENT_PLAN.md](DEVELOPMENT_PLAN.md), [DECISIONS.md](DECISIONS.md), [PRICING.md](PRICING.md), [SMS.md](SMS.md), [PROGRESS.md](PROGRESS.md) |

Where this document and the specification disagree, the specification wins and this
document must be corrected. Decisions referenced as `ADR-nnn` are recorded in
[DECISIONS.md](DECISIONS.md).

---

## 1. Goals and the one rule that shapes everything

Booker is a multi-tenant, multi-industry appointment booking SaaS. Every design choice below
serves the specification's non-negotiable requirement:

> A completely new business industry must be addable using only an industry definition, a
> diary template, booking configuration, terminology, optional custom fields, translations
> and default settings. The generic booking engine must not be modified.

The architecture achieves this by splitting responsibility into independent subsystems that
communicate through narrow contracts (spec §47):

| Subsystem | Owns | Must not know about |
|---|---|---|
| **Booking engine** | Availability, appointment operations, scheduling constraints, conflict prevention, resource allocation | Industries, plan names, Stripe, SMS |
| **Template & configuration** | Industries, diary templates, capabilities, terminology, custom fields | How bookings are validated or stored |
| **Entitlements** | Plan features, limits, usage | Booking algorithms, industries |
| **Commerce (Stripe)** | Subscription billing, customer payments, SMS credit purchases, payment state | Booking rules |
| **SMS wallet** | Purchased, reserved and consumed credits, balance, ledger | Appointments (beyond a reference id) |
| **Notifications** | Templates, scheduling, queue, delivery status | Industries, booking rules |
| **SQL Server** | Persistence, constraints, atomic operations, tenant data integrity | Presentation |
| **ADO.NET executor** | Stored procedure execution, parameter and result mapping, connections | Business rules |

---

## 2. Technology baseline

Versions confirmed against NuGet and npm on 20 Dec 2026 (spec §49 step 3). Patch versions
are re-checked at the start of each phase.

| Area | Choice | Version | Notes |
|---|---|---|---|
| Runtime | .NET (LTS) | **.NET 10** (SDK 10.0.4xx) | .NET 11 is STS; .NET 10 is the current LTS, supported to Nov 2028 (ADR-001) |
| IDE | Visual Studio 2026 | current | Tim's local environment |
| Web | ASP.NET Core MVC + Razor views and partials | 10.0.x | No Blazor, React, Angular or Vue |
| Database | Microsoft SQL Server | 2022+ (compat level 160) | Works on SQL Server 2025 and Azure SQL Database (ADR-004) |
| Data access | Microsoft.Data.SqlClient | 8.0.x | Has a `net10.0` target |
| Database changes | SQL command files + `tools/Booker.DbMigrate` | n/a | Numbered migrations, re-runnable procedures and seeds, checksum journal (ADR-005) |
| Identity | ASP.NET Core Identity (core only), custom ADO.NET stores | 10.0.x | No EF stores (ADR-008) |
| Payments | Stripe.net | 53.x | Pinned API version (ADR-016) |
| SMS | Twilio | 8.x | Behind `ISmsProvider` |
| CSS | Bootstrap | 5.3.x | Colour modes via `data-bs-theme` |
| Icons | Bootstrap Icons | 1.13.x | |
| JS | jQuery | 3.7.1 (needed by unobtrusive validation, ADR-028) | Plus native ES modules and Fetch |
| Unit/integration tests | xUnit v3 | 4.x | |
| Real database tests | Testcontainers.MsSql | 4.x | SQL Server Linux container |
| Architecture tests | Reflection + Roslyn source scanning (xUnit v3) | Roslyn 5.x | ADR-021 |
| End-to-end tests | Microsoft.Playwright (.NET) | 1.6x | |

Third-party dependencies outside this table need a recorded decision.

---

## 3. Solution structure

```
Booker.sln
/src
  /Booker.Web              ASP.NET Core MVC host: controllers, views, view models, CSS, JS,
                           RESX resources, middleware, hosted background workers
  /Booker.Application      Use cases and workflows: booking engine services, availability,
                           configuration resolution, entitlements, payment orchestration,
                           notification scheduling, SMS wallet workflows. Defines ports.
  /Booker.Domain           Entities, value objects, booking rules, configuration contracts,
                           domain exceptions. No dependencies.
  /Booker.Infrastructure   ADO.NET executor, repositories, Identity stores, Stripe adapter,
                           Twilio adapter, email adapter, data-protection key store
/database
  /migrations              Numbered schema migrations (tables, indexes, types, roles), run once each
  /stored-procedures  /functions   Re-runnable CREATE OR ALTER files
  /seed                    Re-runnable reference data; /seed/templates holds the industry templates
  /security                EXECUTE grants, applied on every update
  /runner                  The migration runner's own SQL (create database, journal)
/tests
  /Booker.UnitTests
  /Booker.IntegrationTests     Real SQL Server via Testcontainers
  /Booker.ArchitectureTests
  /Booker.EndToEndTests        Playwright
/docs
```

### 3.1 Project dependency rules

```
Booker.Web ──────────────► Booker.Application ──► Booker.Domain
    │                              ▲
    └──► Booker.Infrastructure ────┘  (implements Application ports)
```

* `Booker.Domain` references nothing (no SqlClient, no ASP.NET, no Stripe).
* `Booker.Application` references only `Booker.Domain` and `Microsoft.Extensions.*`
  abstractions. It declares ports such as `IAppointmentRepository`, `IPaymentGateway`,
  `ISmsProvider`, `IClock`, `IUnitOfWork`.
* `Booker.Infrastructure` implements those ports. It is the **only** project that references
  `Microsoft.Data.SqlClient`, `Stripe.net` and `Twilio`.
* `Booker.Web` is the composition root. It references Infrastructure only to register
  services; controllers depend on Application interfaces.
* Background workers are hosted services inside `Booker.Web` for now (one deployable, lowest
  cost). They depend on Application services only, so they can move to a separate worker
  host later without code changes (ADR-019).

All of these rules are enforced by architecture tests (section 15).

### 3.2 Modules inside Application and Domain

Namespaces are organised by subsystem so architecture tests can enforce isolation:

| Namespace | Contents |
|---|---|
| `Booker.Application.Booking` | The generic booking engine (section 7) |
| `Booker.Application.Configuration` | Templates, capabilities, terminology, custom fields, resolver |
| `Booker.Application.Entitlements` | Plans, features, usage, `ISubscriptionEntitlementService` |
| `Booker.Application.Billing` | Subscription checkout, portal, webhook handling |
| `Booker.Application.Payments` | Customer payments through Stripe Connect |
| `Booker.Application.Sms` | Wallet, packages, segment calculator, auto top-up |
| `Booker.Application.Notifications` | Scheduling, templates, dispatch |
| `Booker.Application.Tenancy` | Tenants, membership, permissions, onboarding |
| `Booker.Application.Management` | Customers, staff, services, resources, locations |

Forbidden references (tested):

* `Booking` must not reference `Entitlements`, `Billing`, `Payments`, `Sms`, `Notifications`
  or any industry identifier.
* `Sms` and `Notifications` must not reference `Booking` internals; they consume booking
  **events** only.
* `Entitlements` must not reference `Booking`.

---

## 4. Request pipeline and tenant resolution

```
HTTPS → Forwarded headers → Exception handler → HSTS → Static files
  → RequestLocalization (user pref → cookie → Accept-Language)
  → Routing → Rate limiting → Authentication (cookie)
  → TenantContextMiddleware → Authorization (roles + permission policies)
  → Antiforgery → Controller → Application service → ADO.NET executor → KB_SP_ procedure
```

### 4.1 Tenant context

* The active tenant is held as a claim (`kb:tid`) in the authentication cookie. It is set at
  sign-in and when the user switches business (`POST /app/switch-business`, which re-issues
  the cookie after verifying membership).
* `TenantContextMiddleware` runs on every `/app` request. It loads the user's membership for
  that tenant through `KB_SP_TenantUser_GetMembership` (cached per user and tenant for 60
  seconds, evicted on membership change) and populates a scoped `ITenantContext`
  (`TenantId`, `TenantUserId`, role, permissions, culture, time zone, currencies).
* If membership is missing or suspended, the request is rejected (403) and the claim is
  cleared.
* **A TenantId from the browser is never used.** View models, routes and JSON payloads do
  not carry it. Repositories take `TenantId` from `ITenantContext`, never from a parameter
  that a controller fills from input.
* Public booking pages (`/book/{slug}`) resolve the tenant from the slug through
  `KB_SP_Tenant_GetPublicProfileBySlug`. That context is read-mostly and limited to public
  booking operations.
* Platform administration (`/admin`) has no tenant context; it uses dedicated `KB_SP_Admin_*`
  procedures that write audit entries.

### 4.2 Defence in depth

1. Authorisation policies check permissions before an action runs.
2. Application services pass `@TenantId` to every tenant-scoped procedure.
3. Every tenant-scoped procedure filters by `@TenantId` and raises error 50403 when a
   referenced row belongs to another tenant.
4. Composite foreign keys `(TenantId, XxxId)` make cross-tenant relationships impossible at
   the storage level (see [DATABASE.md](DATABASE.md) §3).
5. Cross-tenant attack tests run in the integration suite for every subsystem (spec §9).

SQL Server Row-Level Security was considered as a sixth layer and deferred (ADR-007).

### 4.3 Roles and permissions

* **PlatformAdministrator** is a platform-wide Identity role (`KB_UserPlatformRoles`).
* Tenant roles (`BusinessOwner`, `BusinessManager`, `Receptionist`, `StaffMember`,
  `ReadOnly`) are per membership in `KB_TenantUsers` and map to permissions through
  `KB_RolePermissions`.
* Permissions are stable codes, for example `Appointments.Manage`, `Customers.View`,
  `Billing.Manage`, `Sms.Purchase`, `Reports.View`. They are loaded into the tenant context,
  not baked into the cookie, so role changes take effect within the cache window.
* A custom `IAuthorizationPolicyProvider` turns `[RequirePermission("Customers.Manage")]`
  into a policy at runtime. Business owners may get permission customisation later
  (Professional "Advanced permissions" entitlement), using the same tables.

---

## 5. Data access layer (ADO.NET, stored procedures only)

Full SQL conventions are in [DATABASE.md](DATABASE.md). This section covers the C# side.

### 5.1 One shared executor

```csharp
namespace Booker.Infrastructure.Data;

public interface IDatabaseExecutor
{
    Task<int> ExecuteNonQueryAsync(StoredProcedure procedure, Action<ParameterBuilder>? parameters = null,
        CancellationToken ct = default);
    Task<T?> ExecuteScalarAsync<T>(StoredProcedure procedure, Action<ParameterBuilder>? parameters = null,
        CancellationToken ct = default);
    Task<IReadOnlyList<T>> QueryAsync<T>(StoredProcedure procedure, Func<DbRecord, T> map,
        Action<ParameterBuilder>? parameters = null, CancellationToken ct = default);
    Task<T?> QuerySingleAsync<T>(StoredProcedure procedure, Func<DbRecord, T> map,
        Action<ParameterBuilder>? parameters = null, CancellationToken ct = default);
    Task<TResult> QueryMultipleAsync<TResult>(StoredProcedure procedure,
        Func<MultiResultReader, CancellationToken, Task<TResult>> read,
        Action<ParameterBuilder>? parameters = null, CancellationToken ct = default);
    Task ExecuteReaderAsync(StoredProcedure procedure, Func<DbDataReader, CancellationToken, Task> read,
        Action<ParameterBuilder>? parameters = null, CancellationToken ct = default);
}
```

Key properties:

* **`StoredProcedure` is a value type, not a string.** Its constructor only accepts names
  matching `^dbo\.KB_SP_[A-Za-z0-9]+_[A-Za-z0-9]+$`. All names live in one static catalogue,
  `KbProcedures`, for example `KbProcedures.Customer.Get = new("dbo.KB_SP_Customer_Get")`.
  There is no overload that accepts command text, and `CommandType` is always
  `StoredProcedure`. There is no way to run inline SQL through the executor.
* **`ParameterBuilder`** adds explicitly typed parameters: `.Int("@TenantId", id)`,
  `.NVarChar("@Name", value, 200)`, `.Decimal("@Amount", value, 19, 4)`,
  `.DateTime2("@StartUtc", value)`, `.Structured("@StaffIds", "dbo.KB_TT_IdList", rows)`,
  `.OutputBigInt("@AppointmentId")`, `.ReturnValue()`. Null values become `DBNull.Value`.
  `AddWithValue` is never used.
* **Mapping** is explicit: each repository supplies a `Func<DbRecord, T>` that reads columns
  by name with typed accessors (`r.GetInt64("AppointmentId")`, `r.GetNullableString(...)`).
  Column ordinals are resolved once per result set. No reflection-based mapper and no Dapper
  (ADR-006).
* **Transactions** go through a scoped `IUnitOfWork` (section 5.2). When one is active the
  executor enlists the command on its connection and transaction.
* **Timeouts** come from `DatabaseOptions` (default 30 s, per-call override for reports).
* **Cancellation tokens** flow to `ExecuteReaderAsync` and `ReadAsync`.
* **Errors**: `SqlException` is translated by `SqlErrorTranslator`. Known business error
  numbers (50000–59999, see [DATABASE.md](DATABASE.md) §6) become typed domain exceptions such
  as `BookingConflictException`, `CapacityExceededException`, `TenantAccessDeniedException`,
  `ConcurrencyConflictException`, `UsageLimitExceededException`,
  `InsufficientSmsCreditException`. Anything else becomes `DataAccessException`, which keeps
  the original exception as `InnerException` for logging. Exceptions are never swallowed, and
  raw SQL messages never reach users. Controllers map domain exceptions to localised
  messages.
* **Transient faults** (deadlock 1205, Azure transient codes) are retried by the unit of
  work for idempotent commands only, with a maximum of 3 attempts and jittered backoff.
  Deadlocks on booking commands are retried as a whole transaction.
* **Logging**: procedure name, duration and row counts at Debug level. Parameter values are
  never logged (PII and secrets).

### 5.2 Unit of work

```csharp
public interface IUnitOfWork : IAsyncDisposable
{
    Task BeginAsync(IsolationLevel isolation = IsolationLevel.ReadCommitted, CancellationToken ct = default);
    Task CommitAsync(CancellationToken ct = default);
    Task RollbackAsync(CancellationToken ct = default);
}
```

* Scoped per request or per job. One `SqlConnection` per scope, opened lazily.
* Used when one workflow must call several procedures atomically, for example "consume
  monthly appointment quota, then create appointment" (section 9.3).
* Most single operations need no explicit unit of work because the procedure itself is
  transactional (`SET XACT_ABORT ON` and `BEGIN TRAN` inside).

### 5.3 Repositories

Repositories are thin and grouped by aggregate, for example `CustomerRepository`,
`AppointmentRepository`, `SmsWalletRepository`. Each takes `IDatabaseExecutor` and
`ITenantContext`, calls procedures from `KbProcedures`, and maps results to domain objects or
read models. There is no generic repository base and no per-entity executor (spec §7).

---

## 6. Identity (custom ADO.NET stores)

* Registration uses `AddIdentityCore<BookerUser>()` with `.AddRoles<BookerRole>()`,
  `.AddSignInManager()`, `.AddDefaultTokenProviders()`, and `AddAuthentication().AddIdentityCookies()`.
  No EF stores and no default Identity UI. Booker's own Razor views are localised and themed.
* `BookerUser` is a plain class in `Booker.Domain.Identity` with properties matching
  `KB_Users` (UserId, PublicId, UserName, NormalizedUserName, Email, NormalizedEmail,
  EmailConfirmed, PasswordHash, SecurityStamp, ConcurrencyStamp, PhoneNumber,
  PhoneNumberConfirmed, TwoFactorEnabled, LockoutEndUtc, LockoutEnabled, AccessFailedCount,
  PreferredCulture, PreferredTheme).
* `BookerUserStore` in Infrastructure implements:
  `IUserStore`, `IUserPasswordStore`, `IUserEmailStore`, `IUserSecurityStampStore`,
  `IUserLockoutStore`, `IUserTwoFactorStore`, `IUserAuthenticatorKeyStore`,
  `IUserTwoFactorRecoveryCodeStore`, `IUserPhoneNumberStore`, `IUserClaimStore`,
  `IUserLoginStore` (external logins, off until enabled), `IUserAuthenticationTokenStore`,
  `IUserRoleStore` (platform roles only).
* `BookerRoleStore` implements `IRoleStore` and `IRoleClaimStore` for platform roles.
* Every store method calls a `KB_SP_User_*`, `KB_SP_UserClaim_*`, `KB_SP_UserLogin_*`,
  `KB_SP_UserToken_*` or `KB_SP_Role_*` procedure.
* **Concurrency**: `KB_SP_User_Update` takes `@ExpectedConcurrencyStamp` and returns
  `IdentityResult.Failed(ConcurrencyFailure)` when it does not match, matching EF store
  behaviour.
* Password hashing is the standard `PasswordHasher<BookerUser>` (PBKDF2, Identity V3 format).
  No custom hashing.
* Lockout: enabled for all users, 5 failed attempts, 15-minute lockout. Email confirmation
  required before first sign-in to the app area. Password reset and email confirmation use
  Identity token providers. 2FA (authenticator app) is supported by the stores and surfaced
  in account security settings.
* `BookerClaimsPrincipalFactory` adds `kb:tid` (active tenant) and the platform-admin role.
  Tenant permissions are resolved per request (section 4.1).
* Data protection keys are persisted to SQL Server through a custom `IXmlRepository` using
  `KB_SP_DataProtectionKey_*` procedures, so cookies survive restarts and work across
  instances (ADR-009).

---

## 7. The generic booking engine

### 7.1 What the engine knows

The engine (`Booker.Application.Booking` plus `Booker.Domain.Booking`) understands only
generic concepts: appointments, participants (attendees), staff, resources, locations,
services, durations, availability, constraints, capacity, recurrence and status behaviours.

It receives a **`ResolvedBookingConfiguration`** for the tenant. That object is produced
*outside* the engine by `IBookingConfigurationResolver` (Configuration namespace), which
combines:

```
published template version  →  tenant overrides  →  entitlement filter  →  ResolvedBookingConfiguration
```

The engine sees flags and parameters such as `StaffAllocation.Mode = Required`,
`GroupSessions.Enabled = true, MaxCapacity = 12`, `Buffers.Enabled = true`,
`Recurrence.AllowedFrequencies = [Weekly, Fortnightly]`. It never sees an industry code,
template name or plan name, and has no `if (industry == ...)` branches. This is the core
mechanism that lets new industries be added through configuration.

### 7.2 Services

| Service | Responsibility |
|---|---|
| `IAppointmentBookingService` | Create, update, reschedule, resize, cancel, change status, add/remove attendees. Orchestrates validation, guards and persistence. |
| `IAvailabilityService` | Computes bookable slots and diary background (working hours, closures, time off, existing allocations) for a date range. |
| `IBookingRulesService` | Validates a `BookingRequest` against the resolved configuration: notice period, max advance, durations, required staff/resources/location/attendees, status transitions. |
| `IBookingConflictService` | Pre-checks overlaps for fast feedback (the authoritative check is in SQL, section 7.6). |
| `IResourceAllocationService` | Chooses staff/resources when the customer selected "any", respecting service requirements, skills (`KB_StaffServices`), location and capacity. |
| `IRecurrenceService` | Expands recurrence rules in local wall-clock time into UTC occurrences within a bounded horizon. |
| `IBookingPricingService` | Calculates price and deposit server-side from service, duration, resource price overrides and pricing mode. |

### 7.3 Booking requirement model

A service (or combination of services) produces a list of **requirements**:

```
BookingRequirement
  Kind            Staff | Resource | Location | Attendees
  Selector        specific id | any qualified | any of resource type
  Quantity        e.g. 1 technician, 1 bay
  OffsetMinutes   when the requirement starts relative to the appointment start
  DurationMinutes how long it is held (null = whole appointment)
  Exclusive       true = consumes capacity; false = informational (e.g. a customer address)
```

Offsets let one appointment hold different things for different spans. A hair colour
service can hold the stylist for 30 minutes, release them during a 40-minute processing time,
then hold them again for 20 minutes, without any industry-specific code. Each requirement
becomes an **allocation** row with its own blocked interval (start minus preparation buffer
to end plus cleanup or travel buffer).

The five diary behaviours (spec §11) are combinations of requirement kinds, not separate
code paths:

| Behaviour | Requirements generated |
|---|---|
| Staff-based | Staff (exclusive) |
| Group-based | Staff or Resource (exclusive) + Attendees with capacity > 1 |
| Resource-based | Resource (exclusive), Staff optional |
| Location-based | Staff (exclusive) + Location (customer address, non-exclusive) + travel buffer |
| Hybrid | Any combination |

### 7.4 Appointments, attendees and group sessions

* Every booking is a row in `KB_Appointments` with `Capacity` (default 1).
* Customers are always attached through `KB_AppointmentAttendees`; a one-to-one appointment
  has one attendee flagged `IsPrimary`. A class has up to `Capacity` attendees. The same
  tables, procedures and diary code serve both.
* Booking a place in a class adds an attendee to an existing appointment
  (`KB_SP_AppointmentAttendee_Add`), which locks the appointment row and checks capacity
  atomically.
* Optional **service recipients** (a pet, a vehicle, a property, a student) are a generic
  tenant-owned entity with custom fields. Templates name them through terminology. An
  attendee may reference a recipient.

### 7.5 Status behaviours

Statuses are rows in `KB_AppointmentStatuses`, each with **behaviour flags** that the engine
reads instead of status names:

| Code | BlocksCapacity | IsTerminal | IsCancellation | CountsAsAttended | System |
|---|---|---|---|---|---|
| Reserved (temporary hold for payment) | yes, until hold expiry | no | no | no | yes |
| Pending | yes | no | no | no | yes |
| Confirmed | yes | no | no | no | yes |
| CheckedIn | yes | no | no | no | yes |
| InProgress | yes | no | no | no | yes |
| Completed | yes | yes | no | yes | yes |
| Cancelled | no | yes | yes | no | yes |
| NoShow | yes | yes | no | no | yes |

Templates can add **sub-statuses** (for example "Awaiting parts" for workshops, "Vehicle
ready for collection") that map to a base status and inherit its behaviour. Allowed
transitions are data in `KB_AppointmentStatusTransitions`. This is how "Status definitions
must be extensible" and "job status tracking" are met without code changes.

### 7.6 Create-appointment flow and concurrency

```
Controller (thin)
  → IAppointmentBookingService.CreateAsync(request)
      1. Resolve configuration (cached per tenant, invalidated on change)
      2. IBookingRulesService.Validate (notice, durations, required fields, working hours,
         time off, location opening hours)
      3. IResourceAllocationService picks concrete staff/resources where "any"
      4. IBookingPricingService computes price and deposit (never from the browser)
      5. Build allocations with buffers, in UTC
      6. Begin unit of work
         6a. For each registered IBookingCommandGuard: guard.BeforePersistAsync(ctx)
             (e.g. the entitlements module consumes monthly quota here; the engine only
             knows the interface)
         6b. KB_SP_Appointment_Create (authoritative, atomic conflict check + insert +
             outbox event)
         6c. For each guard: guard.AfterPersistAsync(ctx)
      7. Commit
      8. Return result (or a typed failure with a localisable reason)
```

**Authoritative conflict check inside `KB_SP_Appointment_Create`** (ADR-011):

1. `SET XACT_ABORT ON; BEGIN TRAN;`
2. Validate that every referenced staff, resource, service, location and customer belongs to
   `@TenantId` (otherwise raise 50403).
3. **Lock the capacity owners**: `SELECT ... FROM KB_Staff WITH (UPDLOCK, ROWLOCK)` and the
   same for `KB_Resources`, in ascending id order to avoid deadlocks. This serialises
   concurrent bookings that compete for the same staff member or resource, and nothing else.
4. Count overlapping **active** allocations for each locked owner
   (`BlockStartUtc < @newEnd AND BlockEndUtc > @newStart` on the allocation tables, where
   `IsActive = 1` and any hold has not expired). For exclusive owners the count must be 0;
   for pooled resources (capacity > 1) the sum must stay within capacity. Otherwise raise
   51001 (conflict) with the conflicting owner id.
5. Insert the appointment, services, allocations, attendees, status history and a
   `KB_OutboxEvents` row (`AppointmentCreated`) in the same transaction.
6. `COMMIT`.

This gives correct behaviour under concurrency without SERIALIZABLE range locks on large
date ranges. The integration suite fires parallel conflicting requests and asserts exactly
one succeeds (spec §15, §40).

Moves (drag and drop), resizes and edits use `KB_SP_Appointment_Update` /
`KB_SP_Appointment_Reschedule` with the same locking, plus `@ExpectedRowVersion` so an edit
of a stale appointment fails cleanly (409) and the diary restores the original position
(spec §14).

### 7.7 Availability calculation

* `KB_SP_Availability_GetContext` returns, in **one round trip with multiple result sets**,
  everything needed for a date range: working hours, breaks, time off, location hours and
  closures, resource closures, and existing active allocations for the candidate staff and
  resources.
* Slot generation happens in C# in `IAvailabilityService`, because it needs time-zone rules
  (IANA ids, DST) that SQL Server does not handle well. Results are bounded by the visible
  range (diary) or by a maximum search window (public booking, default 60 days).
* The final check in SQL (7.6) is always authoritative. Availability is advisory.

#### 7.7 as built in Phase 8 (public booking)

* A search with no attendees is a probe (ADR-062): times are found before the customer's details are known, and
  the booking itself checks the address, fields and every other rule again.
* The public page (`PublicBookingService`) re-finds the chosen start among the slots of that local day on review
  and on confirmation, and books through `AppointmentBookingService` with `BookingSource.Public` (ADR-061).
* Group services are booked by joining a scheduled session with places left (`KB_SP_Appointment_ListPublicSessions`).

### 7.8 Time zones

* All instants are stored as `datetime2(0)` UTC (`...Utc` columns).
* Tenants and locations store an IANA time-zone id (`Europe/London`, `Europe/Paris`).
  .NET 10 resolves IANA ids on Windows and Linux.
* Working hours, opening hours and recurrence rules are stored in **local wall-clock time**
  plus the zone id, and converted with `TimeZoneInfo` in `Booker.Domain.Time`. Recurrence keeps
  local semantics ("every Tuesday 18:00 Paris time" stays 18:00 across DST).
* Ambiguous or skipped local times at DST transitions follow a documented rule: skipped times
  move forward to the first valid instant; ambiguous times use the first (daylight)
  occurrence. Unit tests cover both transitions for London and Paris.
* Appointments crossing midnight are ordinary UTC intervals; the diary splits them visually.
* The browser's time zone is never assumed. The diary renders in the location's time zone
  and labels it when it differs from the browser's.

### 7.9 Recurrence

* Rules live in `KB_AppointmentRecurrenceRules` (frequency, interval, weekday mask, day of
  month, local start time, zone, end date or count). Exceptions (skip, moved, cancelled
  occurrence) live in `KB_AppointmentRecurrenceExceptions`.
* Occurrences are materialised as normal appointments within a rolling horizon (default 12
  weeks, max 52 occurrences per batch). A daily background job extends the horizon. There is
  never unbounded generation.
* Each occurrence goes through the same conflict check. Conflicting occurrences are reported
  back with options (skip, choose another time) rather than silently dropped.
* "Edit this and future" splits the rule at that occurrence into a new rule.
* As built in Phase 6 (ADR-051 to ADR-053): `RecurrenceService` books each occurrence through
  `AppointmentBookingService.CreateAsync` in its own transaction; a date that cannot be booked becomes a
  `Conflict` exception with the engine's reason code, which staff can skip or book at another time. The horizon
  job is `BookingMaintenanceService`, run by the web host's `BookingMaintenanceWorker` every
  `Booker:Jobs:IntervalMinutes` (default 5; `Booker:Jobs:Enabled=false` turns it off). It also releases expired
  payment holds and passes expired waiting-list offers on. A schedule period (term) ends a series at its last day.
* Usage accounting for recurring occurrences is defined in [PRICING.md](PRICING.md) §4.

### 7.10 Temporary reservations for paid bookings

Paid public bookings follow spec §24:

1. Validate and price the request.
2. `KB_SP_Appointment_Create` with status `Reserved` and `HoldExpiresUtc` (default 15
   minutes). The hold blocks capacity like any active appointment while it is unexpired.
3. Create the Stripe Checkout session on the connected account
   (`KB_BookingPaymentReservations` links them).
4. Webhook `checkout.session.completed` with `payment_status = paid` confirms the appointment
   (`KB_SP_Appointment_ConfirmReservation`, idempotent on the Stripe session id).
5. Expiry or `checkout.session.expired` releases it (`KB_SP_Appointment_ReleaseReservation`).
   Expired holds stop blocking capacity immediately because the conflict check ignores
   them, even before the cleanup job runs.

---

Phase 8 status: the reservation is built in the engine but not used online yet. A public booking that needs a
deposit is refused (`PublicBooking.PaymentUnavailable`, ADR-063) until the Stripe flow above arrives in Phase 10.

## 8. Configuration and industry templates

The template system is specified in [TEMPLATE_SCHEMA.md](TEMPLATE_SCHEMA.md). In summary:

* **Capabilities** are generic, code-implemented features (for example `StaffAllocation`,
  `ResourceAllocation`, `GroupSessions`, `Buffers`, `TravelBuffer`, `Recurrence`,
  `VariableDuration`, `TimeBasedPricing`, `ServiceRecipients`, `WaitingList`,
  `SessionPackages`, `Deposits`, `ConfidentialDetails`, `OnlineMeetings`,
  `LinkedAppointments`, `JobStages`, `AttendanceTracking`, `CustomerPremises`,
  `ServiceAreas`, `SchedulePeriods`). Each has a versioned parameter schema. The catalogue is
  a table (`KB_Capabilities`), seeded from code-owned definitions.
* **Business categories and industries** (`KB_BusinessCategories`, `KB_Industries`) are data.
* **Diary templates** are versioned. A published version is immutable. A template version
  enables capabilities with parameters, defines terminology keys, fields, default services,
  resource types, booking rules, public booking steps, display and colour configuration.
* **Tenants pin** a template version at onboarding. Upgrading to a newer version is an
  explicit, validated operation. Appointments store their own durations, buffers and prices,
  so template changes never rewrite history.
* **Tenant overrides** may change only settings the template marks `overridable`.
* **Terminology** is per culture, resolved in this order: tenant override → industry
  override → template version → platform default RESX.
* **Custom fields** are typed definitions (text, number, date, boolean, choice) attached to
  Customer, ServiceRecipient, Appointment, Resource or Staff, with typed value storage.

JSON is the import/export format for templates, validated against the documented JSON
schema in `/database/seed/templates/schema/template.schema.json` before it is imported by
`KB_SP_TemplateVersion_Import` (which shreds JSON into tables using `OPENJSON`, so the
runtime never stores loose JSON blobs).

The future graphical Template Designer (spec §13) edits a **draft** template version through
the same import/validate/publish procedures, so no C# change is needed to create an industry
that uses existing capabilities.

### 8.1 How a new industry is added (critical acceptance test)

This walkthrough uses the Phase 14 test industry, **Private Music Rehearsal Rooms**, which is
not in the initial catalogue.

| Requirement | Met by (configuration only) |
|---|---|
| Customers book rehearsal rooms | `ResourceAllocation` enabled; diary column type `Resource`; resource type `RehearsalRoom` |
| Rooms have different capacities | `KB_Resources.Capacity` per room; `Attendees` requirement with max = room capacity |
| Rooms have different prices | `TimeBasedPricing` capability (`unit = hour`) with per-resource rate in `KB_ServiceResources.PriceOverride` |
| Configurable durations | `VariableDuration` (`min 60`, `max 480`, `step 30`) |
| Staff allocation optional | `StaffAllocation.mode = Optional` |
| Setup/cleanup buffers | `Buffers` (`preparationMinutes 0`, `cleanupMinutes 15`) |
| Recurring bookings | `Recurrence` (`Weekly`, `Fortnightly`) |
| Room conflicts prevented | Generic resource allocation + authoritative SQL conflict check |
| Online booking | Public steps `["Resource", "Duration", "DateTime", "Details", "Review"]` |
| English/French terminology | Terminology entries for `Term.Resource` (Rehearsal room / Salle de répétition), `Term.Appointment` (Session / Séance), etc. |
| Light/dark themes | Generic; nothing industry-specific exists in CSS |

**What is added:**

1. One JSON template file: `/database/seed/templates/studio.music-rehearsal.v1.json`
   (full example in [TEMPLATE_SCHEMA.md](TEMPLATE_SCHEMA.md) §9).
2. One seed script entry that registers the industry under category 11 (Studio & Creative)
   and imports and publishes the template through `KB_SP_TemplateVersion_Import` and
   `KB_SP_TemplateVersion_Publish`.
3. Optional marketing copy in the RESX files for `/industries` (presentation only).

**What is not touched:** booking engine services, appointment controllers, appointment
procedures, availability, conflict detection, diary JavaScript, appointment schema. An
architecture test asserts that the template folder and seed scripts are the only paths
changed by the Phase 14 commit.

**Phase 14 result:** passed with two files (the template and `005_Industries.sql`); see
[NEW_INDUSTRY_ACCEPTANCE.md](NEW_INDUSTRY_ACCEPTANCE.md).

Two capabilities this walkthrough depends on, `TimeBasedPricing` with per-resource rates and
`VariableDuration`, are **deliberately included in the Phase 4 engine** so that Phase 14 can
pass without core changes. Phase 7's catalogue review must repeat this exercise for all 12
categories before the engine is frozen (DEVELOPMENT_PLAN Phase 4 exit criteria).

---

## 9. Subscription entitlements

Details in [PRICING.md](PRICING.md).

### 9.1 Model

* Plans, prices, features and plan-feature values are data (`KB_SubscriptionPlans`,
  `KB_SubscriptionPlanPrices`, `KB_SubscriptionFeatures`, `KB_SubscriptionPlanFeatures`).
* Features are either **boolean** (`RecurringAppointments`, `GroupBookings`,
  `ResourceScheduling`, `MultipleLocations`, `StripeCustomerPayments`, `Deposits`,
  `WaitingLists`, `SessionPackages`, `EmailReminders`, `AllDiaryViews`, `StandardReports`,
  `AdvancedReports`, `AdvancedPermissions`, `CustomBranding`, `ApiAccess`,
  `PrioritySupport`) or **limits** (`MaximumStaff`, `MaximumLocations`,
  `MaximumBookableResources`, `MonthlyAppointments`), where `NULL` means unlimited (subject to fair use).
* `KB_TenantEntitlementOverrides` allows audited per-tenant exceptions (grandfathering,
  support goodwill).

### 9.2 Service

```csharp
public interface ISubscriptionEntitlementService
{
    Task<EntitlementSet> GetAsync(CancellationToken ct = default);           // current tenant
    Task<bool> IsEnabledAsync(FeatureKey feature, CancellationToken ct = default);
    Task<LimitCheck> CheckLimitAsync(FeatureKey limit, int requested = 1, CancellationToken ct = default);
    Task<UsageSummary> GetUsageAsync(CancellationToken ct = default);
}
```

Cached per tenant for 5 minutes and evicted when a subscription webhook changes the plan.

**As built (Phase 9):** every method takes the tenant id (`GetAsync(int tenantId, …)` and so on) because the
service is also used by guards and jobs outside a request; `Evict(tenantId)` also clears the configuration
resolver's cache. `SubscriptionService` changes plans and overrides (each followed by remediation, §9.4) and
lists the public plans. Values come from `KB_SP_Entitlement_ListForTenant`, built on `KB_FN_TenantCurrentPlan`
and `KB_FN_TenantEntitlements` (ADR-067).

### 9.3 How entitlements reach booking without coupling

* **Capability filtering**: `KB_CapabilityFeatureRequirements` maps capabilities to the
  features they need (for example `Recurrence → RecurringAppointments`,
  `GroupSessions → GroupBookings`). The configuration resolver switches off capabilities whose
  feature is not entitled *before* the engine sees the configuration. The engine sees
  "Recurrence disabled", never "Free plan".
* **Usage limits**: the entitlements module registers an `IBookingCommandGuard`
  (`MonthlyAppointmentQuotaGuard`). Inside the booking unit of work it calls
  `KB_SP_SubscriptionUsage_Consume`, which locks the tenant's usage row for the month and
  raises 52001 if the limit would be exceeded. Because it is the same transaction as the
  insert, the limit is enforced atomically, and a failed booking does not consume quota.
* **Other limits** (staff count, locations) are enforced by the management services through
  `CheckLimitAsync` plus the same atomic consume pattern on creation.
  *As built:* the staff, location and resource procedures call `KB_SP_SubscriptionLimit_Ensure` under a
  tenant-row lock whenever a record would start to count, so every caller is covered; screens use
  `CheckLimitAsync` only for hints (ADR-067). The capability filter is `EntitlementCapabilityFilter` (ADR-070).
* Architecture tests assert that no type in `Booker.Application.Booking` or
  `Booker.Domain.Booking` references `Entitlements`, and that the strings `Free`, `Standard`
  and `Professional` do not appear in booking code.

### 9.4 Downgrades

Data is never deleted. When a tenant exceeds a limit after a downgrade, existing records stay
readable and editable, new operations that would increase usage are blocked, and the UI shows
a remediation banner (for example "choose which staff remain bookable"). Details in
[PRICING.md](PRICING.md) §5.

*As built (ADR-071):* `KB_SP_SubscriptionLimit_Remediate` keeps the first staff and resources in sort order
bookable and makes the rest not bookable, with audit entries; the owner can then swap them. The dashboard, the
plan page (`/app/plan`) and the staff, resource and location lists show what is over or at the limit.

---

## 10. Stripe integration boundaries

All Stripe calls go through ports defined in Application and implemented in
`Booker.Infrastructure.Stripe`:

| Port | Used for |
|---|---|
| `IStripeBillingGateway` | Customers, Checkout (subscription mode), Customer Portal sessions, subscription, invoice and session retrieval |
| `IConnectedAccountGateway` | Standard connected account creation, onboarding links, capability status |
| `ICustomerPaymentGateway` | Checkout on the connected account (deposit or full payment), expiring sessions, refunds |
| `ICreditPurchaseGateway` | Checkout for SMS packages (one-time prices), off-session PaymentIntents for auto top-up (Phase 11) |
| `IStripeWebhookVerifier` | Signature and timestamp verification (`EventUtility.ValidateSignature`) per endpoint secret |

As built in Phase 10, one `StripeGateway` (Stripe.net, lazy `StripeClient`) implements the first three ports. Every
call that creates something carries an idempotency key derived from Booker ids (`kb-customer-{tenant}`,
`kb-account-{tenant}`, `kb-checkout-{tenant}-{checkout}`, `kb-refund-{tenant}-{refund}`), and calls on a connected
account set `Stripe-Account`. Stripe errors become `StripeGatewayException` carrying only Stripe's error type and
code, never customer data. Stripe is switched on when `Stripe:SecretKey` is configured; without it the billing and
payments screens say online payment is not available and the public page will not take paid bookings.

### 10.1 Three money flows, kept separate

| Flow | Stripe account | Merchant of record | Booker tables |
|---|---|---|---|
| SaaS subscription | Platform | Booker | `KB_TenantSubscriptions`, `KB_SubscriptionEvents` |
| SMS credit purchase | Platform | Booker | `KB_SmsCreditPurchases`, wallet ledger |
| Customer appointment payment | Connected account (direct charge) | The business | `KB_AppointmentPayments`, `KB_PaymentRefunds` |

The platform application fee on customer payments is configurable and defaults to 0
(spec §24).

### 10.2 Webhooks

* Two endpoints: `/webhooks/stripe/platform` and `/webhooks/stripe/connect`, each with its own
  signing secret from configuration (never source control).
* The endpoint verifies the signature (with a five-minute timestamp tolerance), inserts the
  event's identity into `KB_StripeWebhookEvents` (unique on `StripeEventId`, so duplicates are
  no-ops), signals the worker and returns 200 quickly. Bodies over 512 KB get 413; anything not
  verifiable gets 400. The payload itself is not stored: only id, type, account, object type
  and object id (ADR-074).
* A worker processes events. For state-bearing objects (subscriptions, checkout sessions,
  payment intents) it **re-fetches the current object from Stripe** instead of trusting the
  event payload, which makes out-of-order delivery harmless. Every state change is applied by
  an idempotent procedure keyed on the Stripe object id.
* Paid subscriptions, paid bookings and SMS credits are activated **only** from verified
  webhook processing, never from the Checkout success redirect. The redirect page shows
  "processing" and polls a status endpoint briefly.
* Failed events are retried with backoff (1, 2, 4 … minutes, capped at six hours) and become
  `Dead` after eight attempts, for the admin area (Phase 13). Claims are leased (`UPDLOCK,
  READPAST`), so several workers never process the same event at once.

### 10.4 Subscription billing as built (Phase 10)

* `/app/billing` (Subscription.Manage) lists the plans with a price in the business's currency.
  Without a live Stripe subscription a plan opens **Checkout** (subscription mode) for the
  configured price; with one, every change, the card, cancellation and invoices go through the
  **Customer Portal**. Price ids come from configuration (`Stripe:Prices`) and are linked to
  `KB_SubscriptionPlanPrices` at start-up; legacy prices keep mapping to their plan (ADR-076).
* `customer.subscription.*` and `checkout.session.completed` (subscription mode) re-fetch the
  subscription and apply it with `KB_SP_TenantSubscription_ApplyStripe`: active and trialing
  are paid, `past_due` starts a grace period (`Stripe:GraceDays`, default 14), everything else
  ends the subscription and the business falls back to the default plan. A cancelled or failed
  subscription never replaces a live one. When the plan changes, the downgrade remediation of
  §9.4 runs (ADR-075).
* `invoice.*` re-fetches the invoice into `KB_BillingInvoices`; the billing page lists all but
  drafts with Stripe's hosted page and PDF.
* After Checkout the page polls `/app/billing/status` until the webhook has arrived.

### 10.5 Customer payments as built (Phase 10)

* `/app/payments` (Financial.Manage) connects a **Standard** account through Stripe's onboarding
  link. Payments are offered only while the account has charges enabled and the
  `card_payments` capability is `active` (`account.updated` and the owner's return both
  re-fetch the account).
* The deposit policy is the template's `Deposits` capability (`defaultMode` None, Fixed,
  Percent or Full, and `defaultValue`), editable on the payments page wherever the template
  lists those paths as overridable. Nothing here knows an industry (ADR-077).
* Paid public booking (spec §24): validate → reserve with the engine's hold (§7.10) → amount
  worked out on the server (`BookingPricingService.Deposit`) → `KB_PaymentCheckouts` row →
  Checkout on the connected account (direct charge, application fee from
  `Stripe:ApplicationFeeBasisPoints`, default 0) → the customer's return page waits and polls
  → `checkout.session.completed` re-fetches the session, records the payment once per
  PaymentIntent and confirms the reservation.
* Releases: the customer's cancel return expires the session and releases at once; an expired
  session releases by webhook; the worker expires the Stripe session of any checkout whose hold
  has ended (holds are 15 minutes, Stripe's minimum is 30). A payment that arrives for a hold
  that has gone, or whose confirmation is refused, is refunded in full automatically (ADR-078).
* Refunds from the payment's page are recorded before Stripe is called, inside a lock that
  refuses more than was paid; Stripe's answer and later `refund.*` / `charge.refund.updated`
  events settle them, including refunds made in the business's Stripe dashboard (ADR-079).

### 10.3 Environments

Stripe keys, webhook secrets, price ids and redirect base URLs come from environment-specific
configuration (`Development`, `Staging`, `Production`). Development and Staging use Stripe test
mode. Production base URL is `https://www.keybooker.com`, read from `AppUrls:PublicBaseUrl`,
never hard-coded in C#.

---

## 11. SMS credit wallet and notifications

Details in [SMS.md](SMS.md).

* Each tenant has one wallet (`KB_SmsWallets`) and an **append-only ledger**
  (`KB_SmsCreditTransactions`). Balances change only inside `KB_SP_SmsWallet_*` procedures that
  write the ledger entry and update the wallet's cached balances in one transaction with a
  `CHECK (AvailableCredits >= 0)` constraint and unique idempotency keys.
* Lifecycle: purchase → available; reserve (before submission) → reserved; consume (on
  provider acceptance and reconciliation) or release.
* **As built (Phase 11):** `SmsWalletService` (reserve, consume, release, settle usage, adjust, history,
  reconcile, release expired) and `SmsCreditService` (packages with price per credit and saving, purchase through
  platform Stripe Checkout via the `ICreditPurchaseGateway` port, applying paid, expired and refunded sessions
  from the webhook processor) over `ISmsWalletRepository`. `/app/sms` (permission `Sms.Purchase`) shows the
  balance, packages, purchases and history. `SmsWalletWorker` releases expired holds and reconciles wallets
  (ADR-080 to ADR-084).
* **As built (Phase 12):** `Notifications/` in Application: `NotificationDispatcher` (send, settle, email the
  business), `SmsAutomationService` (one worker pass; automatic top-up and its webhooks), `SmsSettingsService`
  (settings, preview, warnings), `SmsMessageFormatter`, the `ISmsProvider` port and `INotificationRepository`.
  Infrastructure: `NotificationRepository`, `TwilioSmsProvider`, `DevelopmentSmsProvider`. Web:
  `NotificationWorker` (every 30 s), `SmsCallbacksController` (`/webhooks/sms/{provider}`), `SmsSettingsController`
  (`/app/sms/settings` with live preview), the dashboard warning. ADR-085 to ADR-091; details in SMS.md §5–§8.
* The SMS subsystem consumes booking **events** from the transactional outbox
  (`AppointmentCreated`, `AppointmentRescheduled`, `AppointmentCancelled`,
  `AppointmentStatusChanged`). It never calls booking internals and the booking engine never
  calls SMS code.
* Segment calculation (GSM-7 vs UCS-2, French characters, concatenation) is a pure domain
  service with full unit tests.
* Low-balance alerts are sent by email and dashboard, never by SMS.
* Auto top-up is off by default, uses saved payment methods with off-session PaymentIntents,
  and credits the wallet only after payment confirmation.

### 11.1 Notification infrastructure

* One generic pipeline for email and SMS: `KB_NotificationTemplates` (per culture, per
  channel, per kind) → `KB_NotificationQueue` (scheduled items with a unique idempotency key; as built it also
  serves as the history, with `KB_SmsMessages` and `KB_SmsDeliveryEvents` for SMS) → dispatch worker.
* Before sending, the worker re-reads the appointment state and cancels the notification if
  the appointment was cancelled, moved (a new notification will have been scheduled) or is in
  the past.
* Workers claim with `KB_SP_NotificationQueue_Claim` (as built; designed as `_Dequeue`), which uses
  `READPAST, UPDLOCK, ROWLOCK` and a lease timeout so several workers can run safely.
* No third-party job library (Hangfire and Quartz bring their own SQL). The queue is
  SQL-backed through `KB_SP_` procedures (ADR-019).

### 11.2 Platform administration and dashboard (Phase 13)

* `/admin` (role `PlatformAdministrator`, `_AdminLayout`) covers spec §32 through `AdministrationService`, which
  reuses the subscription, wallet and template services and adds audited procedures for plans, prices, SMS
  packages, industries and webhook requeues. Details and rules: [ADMINISTRATION.md](ADMINISTRATION.md).
* The business dashboard (`/app`) reads `KB_SP_Dashboard_GetSummary` through `DashboardService`; staff utilisation
  is computed in C# from local availability (ADR-096).

---

## 12. Localisation

* Supported cultures come from configuration: `Localization:SupportedCultures = ["en-GB", "fr-FR"]`,
  default `en-GB`. Adding a third language means adding RESX files, terminology rows,
  notification templates and one config entry. No component rewrite (spec §20).
* `RequestLocalizationMiddleware` providers, in order:
  1. `UserPreferenceRequestCultureProvider` (authenticated user's `PreferredCulture` claim),
  2. `CookieRequestCultureProvider` (`.AspNetCore.Culture`),
  3. `AcceptLanguageHeaderRequestCultureProvider` (first visit fallback only).
* The language selector posts to `/culture` which sets the cookie and, when signed in, saves
  the preference through `KB_SP_UserPreference_Set`.
* RESX lives in `Booker.Web/Resources`. Shared strings use a `SharedResource` marker class;
  view-specific strings use view localisation. Keys are stable and dotted, for example
  `Nav.Dashboard`, `Diary.Toolbar.Today`, `Validation.Required`, `Status.Confirmed`.
* Data annotations validation messages are localised via
  `AddDataAnnotationsLocalization`.
* **Industry terminology** comes from the database through `ITerminologyService`
  (`@T["Term.Customer.Plural"]` in views), with the fallback chain in section 8.
* **JavaScript** receives strings through a structured bundle: `GET /i18n/{culture}.json?v={hash}`
  generated from RESX keys prefixed `Js.` plus the tenant's terminology. It is cached and
  versioned. Modules call `kb.i18n.t('Diary.Drop.Failed')`. JS formats dates, times and
  numbers with `Intl.DateTimeFormat` / `Intl.NumberFormat` using the page culture and the
  location's time zone.
* First day of week, date and time patterns come from `CultureInfo` and are passed to the
  diary configuration.
* **Language and currency are independent.** Tenants store an explicit ISO 4217 currency for
  customer pricing; subscriptions and SMS packages carry their own currency per price. A
  `Money` value object (`decimal` amount + `CurrencyCode`) is formatted with the viewer's
  culture but always shows the record's currency. Stripe amounts convert through
  `Money.ToMinorUnits()`.
* Emails and SMS use the recipient's preferred language when known, otherwise the tenant
  default.
* French layout checks (no clipping) are part of the UI test suite.

---

## 13. Themes

* Three modes: Light, Dark, System. Bootstrap 5.3 colour modes via `data-bs-theme` on `<html>`.
* **No flash of wrong theme**: a tiny inline script (CSP nonce) in `<head>`, before any
  stylesheet, sets `data-bs-theme`:
  * signed-in users: the server renders `data-theme-pref="dark|light|system"` from their
    stored preference;
  * anonymous visitors: `localStorage['kb-theme']`;
  * `system` resolves through `matchMedia('(prefers-color-scheme: dark)')` and a change
    listener keeps it live.
* The theme selector in the navigation saves to `KB_UserPreferences` (signed in) or
  localStorage (anonymous).
* **Design tokens**: `wwwroot/css/tokens.css` defines `--kb-*` custom properties (surface,
  border, text, muted, accent, diary grid, current-time line, status colours, buffer hatch)
  for `[data-bs-theme=light]` and `[data-bs-theme=dark]`, layered on Bootstrap's own
  variables. Component CSS uses only tokens. A stylelint rule (`color-no-hex` outside
  `tokens.css`) prevents hard-coded colours.
* Staff, service and status colours chosen by businesses are stored as a palette key (for
  example `teal`, `amber`) rather than raw hex. Each key has light and dark variants with
  tested contrast, so user choices stay readable in both modes. Template colour configuration
  uses the same keys.
* Charts read colours from CSS variables at render time and re-render on theme change.
* Target: WCAG 2.2 AA (contrast checked by automated axe tests in Playwright for both modes).

---

## 14. User interface architecture

* Layouts: `_MarketingLayout` (public site), `_AppLayout` (left sidebar, top toolbar, content,
  optional contextual panel; offcanvas on mobile), `_PublicBookingLayout`, `_AdminLayout`.
* Reusable Razor partials and tag helpers for: page header, empty state, data table with
  paging, form field (label, input, validation, help text, all localised), confirmation
  modal, toast container, loading indicator, entitlement upgrade prompt.
* JavaScript is native ES modules under `wwwroot/js/modules` (`diary/`, `forms/`,
  `theme.js`, `i18n.js`, `toast.js`, `http.js` with antiforgery header and error mapping).
  jQuery is used where Bootstrap or validation integration benefits from it.
* **The diary** is a bespoke, generic module (`wwwroot/js/modules/diary/`): day, week,
  month, staff columns, resource columns, agenda; drag, resize, keyboard and touch
  alternatives; current-time line; buffers; tooltips; filters. It is driven entirely by the
  resolved configuration (column type, slot interval, visible fields, terminology, colours)
  delivered as JSON. It loads only the visible range from
  `KB_SP_Appointment_ListForDiary`. A commercial calendar library was considered and rejected
  (ADR-020).
* On mobile, the diary defaults to the agenda or single-day view with large touch targets.
  Every drag action has a menu or form alternative.
* URL structure follows spec §36 with named routes (`/app/diary`, `/book/{slug}`, `/admin`).

---

## 15. Testing strategy

| Suite | Scope | Infrastructure |
|---|---|---|
| **Unit** (`Booker.UnitTests`) | Duration and buffer maths, booking rules, recurrence expansion with DST, time-zone conversion, group capacity, pricing, entitlement resolution, capability filtering, SMS segment calculation, low-balance thresholds, template validation, SQL error translation | No I/O |
| **Integration** (`Booker.IntegrationTests`) | Every stored procedure through the real executor and repositories; CRUD per aggregate; tenant isolation attacks; **concurrent booking** (parallel tasks, exactly one wins); usage consumption under concurrency; SMS wallet reserve/consume/release under concurrency and duplicate idempotency keys; Identity store behaviour; webhook idempotency and out-of-order handling with recorded Stripe fixtures | SQL Server in Docker via Testcontainers; dacpac deployed per test run; each test class uses fresh tenants |
| **Stripe** | Checkout, webhooks, upgrades, downgrades, refunds, credit purchases, auto top-up | Stripe test mode with Stripe CLI event forwarding (opt-in, needs keys); recorded fixtures for CI |
| **Architecture** (`Booker.ArchitectureTests`) | Project and namespace dependency rules; no `CommandType.Text`; no `SqlCommand.CommandText` assignments outside the executor; Roslyn scan of string literals for SQL statements in runtime projects; all `KbProcedures` names match `dbo.KB_SP_` and exist in `/database/stored-procedures`; no EF Core package references; database object naming conventions (parsed from the SQL project); no industry identifiers or plan names in booking namespaces; SMS and entitlement modules don't reference booking internals | Reflection, Roslyn, file system |
| **End-to-end** (`Booker.EndToEndTests`) | Registration, onboarding, appointment create/reschedule/cancel, public booking, theme switching, language switching, upgrade, buying SMS credits, accessibility (axe) in light and dark | Playwright against the app with a containerised database |

Rules (spec §40, §44):

* Tests must pass before a phase is marked complete. Results are recorded in
  `docs/TEST_RESULTS.md` with the exact command, date, result and environment.
* Database concurrency is always tested against real SQL Server, never only mocks.
* Test projects may contain SQL for test setup and assertions; runtime projects may not
  (ADR-022).

---

## 16. Security summary

* HTTPS only, HSTS, secure + HttpOnly + SameSite=Lax cookies, antiforgery on all unsafe
  requests (header for fetch), output encoding by Razor, strict CSP with nonces.
* Rate limiting (`Microsoft.AspNetCore.RateLimiting`) on login, registration, password reset,
  public booking and webhook endpoints. Public booking forms also use a honeypot and a
  time-to-submit check; a CAPTCHA provider can be added behind an interface if abuse appears.
* Secrets: user-secrets in Development, environment variables or a key vault in hosted
  environments. Never in source control.
* Database: the application login is a member of `kb_app_executor`, which has `EXECUTE` on
  approved procedures only and no table permissions; ownership chaining gives procedures table
  access. A separate deployment login owns schema changes. Procedures must not use dynamic SQL
  (it would break ownership chaining and the security model) (ADR-010).
* Audit: sensitive operations (role changes, plan changes, wallet adjustments, admin actions,
  data exports and deletions) write `KB_AuditLogs` inside the same procedure.
* Logging excludes passwords, tokens, card data (never received), appointment notes and
  other sensitive PII.
* Privacy: customer data export, deletion workflow (anonymise customer while keeping
  financial records), retention settings, communication preferences, privacy notices.
  Health and therapy appointment notes are restricted by the `ConfidentialDetails`
  capability and permission checks, and never appear in SMS or email bodies.

---

## 17. Deployment overview

Detailed in [DEPLOYMENT.md](DEPLOYMENT.md) (written in Phase 15, with health probes, a start-up configuration
check, SMTP email, a shared key ring and payment reconciliation; ADR-099 to 103). Architectural constraints:

* Environments: Development (local SQL Server or container), Staging, Production.
* Database deployment: `tools/Booker.DbMigrate` applies the SQL files in `/database` under the
  deployment identity, journalled in `KB_SchemaVersions` (DATABASE §9). Never at application
  start-up and never from a web request (spec §43).
* The application is a single ASP.NET Core process hosting web and workers. Hosting target
  (Azure App Service, a VM or another host) is an open question for Tim; nothing in the
  design depends on it.

---

## 18. Open questions for review

These do not block Phase 1 but should be settled before the phase noted.

| # | Question | Proposed default | Needed by |
|---|---|---|---|
| Q1 | Hosting target and region (Azure App Service + Azure SQL, or other)? | Host-agnostic; Azure UK South is a natural fit | Phase 15 |
| Q2 | Free plan and resource-based industries: "All industry templates" is a Free feature but "Resource scheduling" is Standard. | Free allows resources as the diary column up to 1 resource (mirrors 1 staff); multi-resource and staff+resource combinations need Standard. See [PRICING.md](PRICING.md) §3 | Phase 9 |
| Q3 | Stripe Connect account type | Stripe-hosted onboarding with the business as merchant of record (direct charges); confirm the current recommended account configuration at Phase 10 | Phase 10 |
| Q4 | SMS sender identity | Alphanumeric sender id "KeyBooker" or business name (UK/FR allow; replies not supported) | Phase 12 |
| Q5 | Travel time between customer premises | Configured travel buffer per service/staff; mapping API is a later, optional provider | Phase 6 |
