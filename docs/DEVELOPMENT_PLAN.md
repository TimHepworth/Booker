# Booker Development Plan

| | |
|---|---|
| Document status | Phase 0 deliverable, awaiting review |
| Source | `BOOKER_SPECIFICATION.md` §41 (mandatory phased workflow) |

Phases run strictly in order. A phase is complete only when its acceptance criteria are met,
the solution builds, its tests pass (with real results recorded in `TEST_RESULTS.md`),
documentation is updated, and the phase completion report (spec §45) is written in
`PROGRESS.md`.

Each phase lists **scope**, **depends on**, **key deliverables**, **acceptance criteria** and
**tests**. "Generic proof" criteria are added where a phase must show that industry and plan
logic stay out of the engine.

---

## Standard phase checklist

**Start:** read ARCHITECTURE, PROGRESS, DECISIONS; review current code; confirm package versions;
list dependencies; write the step list and acceptance criteria into PROGRESS.md.

**End:** `dotnet build Booker.sln` succeeds with zero warnings treated as errors in `src`;
the migration runner builds a clean database; `dotnet test` for relevant suites;
architecture tests pass; fix failures; update docs; record results; commit.

---

## Phase 0: Architecture (this phase)

* **Deliverables:** ARCHITECTURE.md, DATABASE.md, TEMPLATE_SCHEMA.md, DEVELOPMENT_PLAN.md,
  DECISIONS.md, PROGRESS.md, TEST_RESULTS.md, PRICING.md, SMS.md; CLAUDE.md and the
  specification committed to the repository.
* **Acceptance:** documents cover every Phase 0 "Define" item (spec §41); the architecture
  demonstrates adding a new industry without engine changes (TEMPLATE_SCHEMA §9,
  ARCHITECTURE §8.1); reviewed by Tim.

---

## Phase 1: Foundation

**Depends on:** Phase 0 approved.

**Steps**

1. Solution and projects per ARCHITECTURE §3 targeting `net10.0`; `Directory.Build.props`
   (nullable, implicit usings, `TreatWarningsAsErrors` in `src`, analyzers);
   `Directory.Packages.props` (central package management); `.editorconfig`; `global.json`
   pinning the SDK feature band.
2. `/database` SQL command files with folders per spec §5 and the `tools/Booker.DbMigrate` runner
   (ADR-005, revised); security roles; seed framework and `KB_SchemaVersions`.
3. Core tables: tenancy, identity, roles/permissions, user preferences, data protection keys,
   audit log, settings; their procedures (DATABASE §7 "Tenancy and identity").
4. `IDatabaseExecutor`, `StoredProcedure`, `ParameterBuilder`, `DbRecord`, `MultiResultReader`,
   `IUnitOfWork`, `SqlErrorTranslator`, `KbProcedures` catalogue.
5. Custom Identity stores (users, platform roles, claims, logins, tokens, lockout, 2FA, security
   stamp); data protection `IXmlRepository`.
6. Authentication: register, confirm email (development email sink), login, logout, lockout,
   password reset, account security page.
7. Tenancy: business registration (owner + business name + slug), tenant context middleware,
   membership validation, switch business, permission policy provider.
8. Layouts (`_MarketingLayout`, `_AppLayout`), Bootstrap 5.3, Bootstrap Icons, design tokens,
   theme selector (light/dark/system, no flash), language selector (en-GB/fr-FR), RESX
   infrastructure, JS i18n bundle endpoint.
9. Test projects: unit, integration (SQL Server, migration-runner deploy fixture, app-role
   login), architecture (dependency rules, no inline SQL, procedure naming, no EF), E2E
   skeleton with the Phase 1 journeys.

**Acceptance (spec)**

* A user can register, create a business, log in, switch language and switch theme.
* All database access uses stored procedures (architecture tests green).
* Two businesses have isolated data (integration tests: user of tenant A cannot read or change
  tenant B's settings, membership or preferences, and switching to a non-member tenant is
  rejected).

**Tests:** executor (parameters, outputs, return values, TVPs, multiple result sets,
cancellation, timeouts, error translation), Identity store contract tests, tenant isolation,
architecture rules, E2E register/login/theme/language.

---

## Phase 2: Template configuration

**Depends on:** Phase 1.

**Scope:** categories, industries, capability catalogue, template JSON schema 1.0 and
`TemplateValidator`, import/publish/retire procedures, immutability, terminology (with fallback
chain), translations, custom field definitions and values, tenant overrides, configuration
resolver (without entitlement filter, which arrives in Phase 9 behind an interface), template
loader and caching.

**Acceptance:** two different templates (`salon.treatment`, `education.lessons`) load and
resolve without changes to generic application logic; a published version cannot be modified;
terminology resolves per culture with fallback.

**Tests:** validator rules (each rule in TEMPLATE_SCHEMA §4), import/export round trip,
immutability, override validation, terminology fallback, architecture test "no template or
industry codes in generic code".

---

## Phase 3: Core business management

**Depends on:** Phase 2.

**Scope:** customers (list, search, create, edit, contacts, notes, preferences, service
recipients, history placeholders backed by real queries), staff (directory, services,
working hours, breaks, holidays, time off, locations, colours, link to user), services
(categories, durations, pricing modes, buffers, requirements, online visibility), resources
(types, capacity, availability, closures), locations (addresses, time zones, opening hours,
closures). Onboarding wizard steps 1–8 (spec §17), resumable, with template defaults.

**Acceptance:** a salon and a driving instructor use the same management components with
different terminology and fields.

**Tests:** CRUD integration per aggregate; cross-tenant attacks per aggregate; E2E onboarding
for two industries; French layout check.

---

## Phase 4: Generic booking engine

**Depends on:** Phase 3.

**Scope:** requirement model, allocations with offsets and buffers, availability service and
context procedure, rules service, allocation service ("any" staff/resource), pricing service
(Fixed, PerHour with per-resource/staff rates), variable durations, `countsAsAttendees`
validation, create/update/reschedule/cancel/status change, status behaviours and transitions,
temporary holds, `IBookingCommandGuard` extension point, outbox events, conflict detection and
transactional persistence, time-zone handling.

**Acceptance:**

* Multiple industry configurations use the same engine (salon staff booking, workshop
  staff+bay booking, studio resource booking with per-room pricing).
* Concurrent conflicting bookings cannot both succeed (parallel integration test, N ≥ 20
  attempts, exactly one success per contested slot).
* **Engine freeze review:** walk all 12 category templates and the rehearsal-rooms template
  through the requirement model on paper and in tests; any missing generic capability is added
  now, before the freeze.

**Freeze:** after this phase the engine is under change control (spec §42): ADR, generic tests,
retest all templates, review of modified files.

---

## Phase 5: Universal diary interface

**Depends on:** Phase 4.

**Scope:** diary module (day, week, month, staff columns, resource columns, agenda), editor
(offcanvas/modal), drag/drop and resize with server revalidation and rollback, filters, date
navigation, today, date picker, working hours and unavailable shading, buffers, current-time
line, tooltips, keyboard and touch alternatives, mobile agenda/day views, light/dark, en/fr.

**Acceptance:** switching templates changes diary presentation without duplicating diary code;
failed drags restore position with a localised reason.

**Tests:** E2E create, move, resize, cancel in both themes and languages; JS module unit tests
for layout maths (run with Node in CI); accessibility (axe).

---

## Phase 6: Advanced booking

**Depends on:** Phase 5.

**Scope:** recurrence (rules, exceptions, horizon job, this/future edits), group sessions and
capacity, attendance, waiting lists, multiple services, session packages, travel buffers,
service areas, resource combinations, linked appointments, schedule periods.

**Acceptance:** each capability can be enabled or disabled through configuration, with tests
proving the engine behaves correctly in both states.

**Tests:** recurrence across DST in London and Paris; capacity concurrency; waiting list offer
on cancellation; package balance under concurrency.

---

## Phase 7: Industry catalogue

**Depends on:** Phase 6.

**Scope:** all 12 templates (TEMPLATE_SCHEMA §7) with diary layouts, terminology (en/fr),
default services, resource types, booking settings, fields, translations, industries per
category, marketing `/industries` content.

**Acceptance:** all 12 industries operate through the same engine; no new industry-specific
appointment code (architecture test + diff review).

---

## Phase 8: Public online booking

**Depends on:** Phase 7.

**Scope:** `/book/{slug}`, configurable steps, availability search, service/class/resource/staff
selection, customer details, review, confirmation, manage/cancel link with cancellation rules,
temporary paid-booking reservations (payment itself arrives in Phase 10; until then a
payment-required service cannot be booked online), rate limiting and anti-spam, privacy notice,
en/fr.

**Acceptance:** customers book appointments for different industries using the same backend
services; prices and availability are recalculated server-side on confirmation.

---

## Phase 9: Subscription entitlements

**Depends on:** Phase 8.

**Scope:** plans, features, plan features, overrides, `ISubscriptionEntitlementService`,
capability-feature filtering in the resolver, `MonthlyAppointmentQuotaGuard`, staff/location/
resource limits, usage display, upgrade prompts, downgrade remediation, subscription state model
(Stripe wiring in Phase 10).

**Acceptance:** plan restrictions are enforced server-side; the booking engine contains no
subscription-specific branches (architecture tests: no `Entitlements` references and no plan
names in booking namespaces).

**Tests:** quota concurrency (limit 50, 60 parallel creates → exactly 50 succeed), downgrade
preserves data, capability filtering.

---

## Phase 10: Stripe commerce

**Depends on:** Phase 9.

**Scope:** Stripe Billing, Checkout, Customer Portal, upgrades/downgrades, webhook inbox and
processing, Stripe Connect onboarding and capability checks, deposits and full payments via
direct charges, reservation confirmation, refunds, billing history and invoices.

**Acceptance:** payments work in Stripe test mode; duplicate webhooks don't duplicate
transactions; paid bookings don't confirm without verified payment.

**Tests:** signature verification, idempotency, out-of-order events, expired reservation
release, refund flows; Stripe CLI-driven tests documented and run with test keys.

---

## Phase 11: SMS credit wallet

**Depends on:** Phase 10.

**Scope:** packages and prices, quantity discount display, Stripe credit purchases, wallet
ledger, reservations, consumption, release, adjustments, history, reconciliation.

**Acceptance:** credits only added after verified payment; credits cannot be double-counted or
overspent (concurrency and idempotency tests).

---

## Phase 12: SMS reminders

**Depends on:** Phase 11.

**Scope:** Twilio provider, templates en/fr, segment calculator and preview, reminder rules and
scheduling from outbox events, dispatch worker, delivery callbacks, low-balance alerts by email
and dashboard, optional automatic top-up.

**Acceptance:** businesses on all three plans can buy credits and send transactional reminders;
failed or duplicate operations preserve correct wallet balances.

---

## Phase 13: Dashboards and administration

**Depends on:** Phase 12.

**Scope:** business dashboard (real data only), platform admin (businesses, categories,
industries, templates and versions, plans and entitlements, pricing, SMS packages, transactions,
webhook and notification failures, platform statistics, logs), audit history.

**Acceptance:** administrators can manage pricing, templates and entitlements without code
changes, within existing generic capabilities.

---

## Phase 14: New industry acceptance test

**Depends on:** Phase 13.

**Scope:** add **Private Music Rehearsal Rooms** using only TEMPLATE_SCHEMA §9 artefacts.

**Acceptance:** all requirements in spec Phase 14 pass; the commit touches only template,
seed and translation files (architecture test compares the changed file list against an
allow-list); every changed file is documented. If a core change is needed, the test has failed:
design the generic capability (spec §42), freeze, repeat.

---

## Phase 15: Security and production readiness

**Depends on:** Phase 14.

**Scope:** security review, tenant isolation sweep, database permission review, SQL performance
review with realistic data volumes, concurrent booking load tests, Stripe and SMS
reconciliation, accessibility, mobile, theme and translation reviews, error handling review,
DEPLOYMENT.md, production configuration, deployment verification.

**Acceptance:** spec §46 definition of done, verified item by item.

---

## Environment prerequisites (before Phase 1)

| Need | Where |
|---|---|
| .NET 10 SDK | Tim's machine (Visual Studio 2026 includes it); cloud workspace needs installing |
| SQL Server 2022+ | Local Developer edition or Docker `mcr.microsoft.com/mssql/server:2022-latest` |
| Docker | For Testcontainers integration tests |
| SQL project tooling | VS 2026 SQL projects support, or `dotnet build` with Microsoft.Build.Sql |
| Playwright browsers | `pwsh bin/Debug/net10.0/playwright.ps1 install` |
| Stripe test account + CLI | Phase 10 |
| Twilio test credentials | Phase 12 |
