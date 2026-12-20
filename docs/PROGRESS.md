# Booker Progress

_Last updated: 20 Dec 2026_

## Current phase

**Phase 0: Architecture**, documentation complete, **awaiting Tim's review**.
Phase 1 must not start until Phase 0 is reviewed and approved.

## Build status

No application code exists yet, so there is nothing to build. No build or test commands have
been run. See [TEST_RESULTS.md](TEST_RESULTS.md).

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

* Phase 0 architecture documentation.

## Outstanding requirements

* Phases 1–15 (see DEVELOPMENT_PLAN.md).
* Commit DEPLOYMENT.md in Phase 15.

## Open questions for Tim

| # | Question | Proposed default | Needed by |
|---|---|---|---|
| Q1 | Hosting target | Host-agnostic design; Azure UK South suggested | Phase 15 |
| Q2 / P2 | Free plan with resource-based industries | 1 bookable resource on Free (PRICING §3) | Phase 9 |
| Q3 | Stripe Connect account configuration | Direct charges, business as merchant (ADR-017) | Phase 10 |
| Q4 | SMS sender identity | Alphanumeric sender id | Phase 12 |
| Q5 | Travel time source | Configured buffers; mapping API later | Phase 6 |
| P1 | EUR prices for plans and SMS packages | Tim sets them in Stripe | Phase 10 |
| ADR-020 | Bespoke diary vs FullCalendar Premium licence | Bespoke | Phase 5 |

## Next action

Tim reviews the Phase 0 documents and answers or accepts the proposed defaults. Then Phase 1
(Foundation) starts, on a machine with the .NET 10 SDK and Docker or SQL Server available.
