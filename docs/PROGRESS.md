# Booker Progress

_Last updated: 21 Dec 2026_

## Current phase

**Phase 15: Security and production readiness**, complete, **awaiting Tim's review**. One critical finding needs
Tim: the committed `sa` password in `appsettings.json` must be rotated (SECURITY_REVIEW finding 1).

## Build status

`dotnet build Booker.sln`: succeeded, 0 warnings, 0 errors (21 Dec 2026). All 701 tests pass.
See [TEST_RESULTS.md](TEST_RESULTS.md).

## Visual polish (after Phase 15)

Requested by Tim after Phase 15. Design refresh on the existing tokens (ADR-104): Inter typeface, refined light and
dark palettes, shadows, radii, buttons, form fields, tables, dropdowns, badges; a new logo mark; a redesigned home
page (product preview, features, three steps, call to action, footer); polished app sidebar and toolbar, dashboard
tiles, public booking choices and sign-in pages. 37 new English and French strings. No behaviour change. 701 tests
pass, including the every-page accessibility, theme, language and phone sweep.

## Home page headline (after the home page imagery)

Requested by Tim: lead on the appointment book being tailored to the visitor's own business, with the low price as
the second selling point. New eyebrow, headline and lead in English and French, and a highlighted line saying it is
free to start with low-cost plans. No figures on the home page: prices stay on the pricing page only. The sectors
row heading now says each business is set up for its kind of work from day one.

## Home page imagery (after the visual polish)

Requested by Tim: more imagery and less detail on the home page. The hand-drawn diary preview, the six-feature grid
and the three steps are replaced by real product screenshots (diary, dashboard and a phone booking page) in browser
and phone frames, and a row of six example sectors linking to the industries page (ADR-105). The copy is cut to a
headline, one sentence per section and the call to action; the language, theme, SMS and payment detail is gone
from the home page (the features themselves are unchanged). Screenshots exist in English and French, light and
dark, as WebP in `wwwroot/img/home` (about 0.6 MB in all, each visitor downloads about 230 KB). 15 new strings, 31
unused ones removed. 721 tests pass.

## Phase 15 completion report (spec §45)

| | |
|---|---|
| **PHASE** | 15: Security and production readiness |
| **STATUS** | Complete, pending review. Not production-ready until finding 1 is fixed and live Stripe and Twilio runs are done |
| **IMPLEMENTED** | Security review ([SECURITY_REVIEW.md](SECURITY_REVIEW.md)) with automated checks of anonymous access, roles, antiforgery, raw HTML and redirects. Tenant isolation sweep over every page and form with an id. Database permission review (app login, role grants, no dynamic SQL). SQL performance with 47,000 appointments and 30,000 customers; concurrent booking load test. Stripe and SMS wallet reconciliation (procedure, six-hourly job, `/admin/reconciliation`). Whole-site accessibility, theme, translation and phone sweep. Production setup: SMTP email (MailKit), start-up configuration check, `/health/live` and `/health/ready`, forwarded headers, shared and encrypted key ring, `appsettings.Production.json`, `DbMigrate --verify`. [DEPLOYMENT.md](DEPLOYMENT.md) |
| **DATABASE OBJECTS CREATED** | 2 procedures: `KB_SP_Health_Check`, `KB_SP_PaymentReconciliation_Check`. No migration |
| **FILES CREATED OR MODIFIED** | Infrastructure: `Email/SmtpEmailSender`, `Data/ConnectionStringReview`, `PaymentReconciliationRepository`, `KbProcedures`, DI, MailKit package. Application: `Payments/PaymentReconciliation`. Web: `ProductionReadiness`, `DatabaseHealthCheck`, `PaymentReconciliationWorker`, `Program`, `SecurityHeadersMiddleware` (COOP, status-page nonce), `StripePriceSync` (resilient start), admin reconciliation page and navigation, `appsettings.Production.json`, site CSS (outline button contrast), admin industries table, home layout, 22 EN/FR strings. Migrator: `--verify`. Tests: listed in TEST_RESULTS. Docs: DEPLOYMENT, SECURITY_REVIEW, DECISIONS ADR-099 to 103, DATABASE §7, ARCHITECTURE §17, TEST_RESULTS, PROGRESS |
| **TESTS EXECUTED** | 701: unit 351 (including 20 Node tests run as one), architecture 51, integration 260, end-to-end 39. All passed. Live Stripe and Twilio: not executed (no credentials) |
| **BUILD RESULT** | Succeeded, 0 warnings |
| **ARCHITECTURAL COMPLIANCE** | Pass: no engine change; the web layer no longer references SqlClient |
| **STORED PROCEDURE COMPLIANCE** | Pass: 2 new `KB_SP_` procedures in the catalogue; no inline SQL in application code; the app role can only execute procedures |
| **TENANT ISOLATION** | Pass: endpoint-table sweep, reconciliation scoped per business |
| **THEME / LOCALISATION COMPLIANCE** | Pass: every page in light, dark and system themes, English and French, desktop and phone, axe clean |
| **INDUSTRY INDEPENDENCE** | Pass: unchanged |
| **KNOWN ISSUES** | See below |
| **NEXT PHASE** | None in the plan. Visual polish requested by Tim, as a separate PR |

### Spec §46 definition of done, item by item

| Requirement | Evidence | Met |
|---|---|---|
| Solution builds | `dotnet build Booker.sln`, 0 warnings | Yes |
| Database deployment works | Migrator creates and updates the test databases every run; `--verify` tested | Yes |
| Identity authentication works | Phase 1 tests; lockout, confirmation, reset | Yes |
| Tenant isolation works | Per-feature tests and the Phase 15 sweep | Yes |
| All data persistence uses stored procedures | Architecture tests; app role can only execute `KB_SP_` | Yes |
| No inline SQL exists in runtime C# | Architecture tests | Yes |
| Database naming conventions are enforced | `DatabaseConventionTests` | Yes |
| Businesses can register | Phase 1 and 2 journeys | Yes |
| All 12 templates work | Catalogue theories cover every template (13 including rehearsal rooms) | Yes |
| Generic booking engine works | Phase 4 to 6 tests; engine frozen | Yes |
| Appointment conflicts are prevented | Race tests; Phase 15 load test | Yes |
| Day/week/month diaries work | Phase 5 browser tests | Yes |
| Appointment drag/drop works | Phase 5 browser tests | Yes |
| Public online booking works | Phase 8 tests | Yes |
| Three subscription tiers work | Phase 9 tests | Yes |
| Free registration requires no card | Phase 9 tests | Yes |
| Stripe Billing works | Phase 10 tests against a fake Stripe | **Automated only**: live test-mode run pending credentials |
| Stripe Connect works | Phase 10 tests against a fake Stripe | **Automated only**: as above |
| Appointment deposits work | Phase 10 tests | **Automated only**: as above |
| Prepaid SMS credits work | Phase 11 tests | **Automated only**: live purchase pending credentials |
| SMS quantity discounts work | Phase 11 tests | Yes |
| Low-balance alerts work | Phase 12 tests | Yes |
| Automatic top-up works | Phase 12 tests against a fake Stripe | **Automated only**: as above |
| English localisation is complete | Key parity, sweep finds no key shown | Yes |
| French localisation is complete | Key parity, translation review test, sweep | Yes |
| Light theme works | Sweep | Yes |
| Dark theme works | Sweep | Yes |
| System theme works | Sweep (system following light and dark) | Yes |
| Mobile layouts work | Sweep at 390 px | Yes |
| Automated tests pass | 701 passed | Yes |
| New industry acceptance test passes | Phase 14; allow-list test fixed for squash merges | Yes |
| Deployment documentation is complete | DEPLOYMENT.md | Yes |

**Production readiness is not claimed yet.** Two things remain, neither of them code: rotating the committed `sa`
password (and moving the connection string to environment configuration), and running the Stripe and Twilio
scenarios of STRIPE_TESTING §4 to §8 in test mode with real credentials, then once live.

### Phase 15 notes and known limitations

* Finding 1 (committed `sa` password) is left for Tim to rotate; the file was not changed.
* When many customers ask for "anyone" at once, a request whose chosen stylist was just taken is refused instead
  of trying the next stylist; the customer picks again. Recorded, not changed (engine frozen).
* Customer "contains" search scans the business's customers (about 150 ms at 20,000); fine well beyond that.
* The hosting provider is still open (ARCHITECTURE Q1); DEPLOYMENT.md is host-agnostic.

## Phase 14 completion report (spec §45)

| | |
|---|---|
| **PHASE** | 14: New industry acceptance test |
| **STATUS** | Passed, pending review |
| **IMPLEMENTED** | **Private Music Rehearsal Rooms** added through configuration only: template `studio.music-rehearsal` v1 and industry `MusicRehearsalRooms` with English and French names. Every spec requirement (rooms, capacities, per-room prices, durations, optional staff, cleanup buffers, recurrence, conflict prevention, online booking, English/French terminology, light/dark themes) proved by tests against the generic engine. Architecture test checks the industry's commit against an allow-list and the documentation. Full report: [NEW_INDUSTRY_ACCEPTANCE.md](NEW_INDUSTRY_ACCEPTANCE.md) |
| **DATABASE OBJECTS CREATED** | None. Seed: one industry row and two names in `005_Industries.sql`; one template file |
| **FILES CREATED OR MODIFIED** | Industry commit: `database/seed/templates/studio.music-rehearsal.v1.json`, `database/seed/005_Industries.sql`. Tests: `MusicRehearsalRoomsTests`, `RehearsalStudio`, `RequiredFields`, `NewIndustryAdditionTests`, `Phase14RehearsalRoomsTests`; `SeedTemplateTests`, `IndustryCatalogueTests`, `PublicBookingTests` extended. Docs: NEW_INDUSTRY_ACCEPTANCE.md, DECISIONS ADR-097 and 098, TEMPLATE_SCHEMA §2 note, TEST_RESULTS, PROGRESS |
| **TESTS EXECUTED** | 696: unit 350 (including 20 Node tests run as one), architecture 47, integration 244, end-to-end 35. All passed |
| **BUILD RESULT** | Succeeded, 0 warnings |
| **ARCHITECTURAL COMPLIANCE** | **Pass: the core architectural test.** No booking engine, controller, CRUD service, availability, conflict detection, appointment procedure, diary JavaScript or schema change (checked by `NewIndustryAdditionTests`) |
| **STORED PROCEDURE COMPLIANCE** | Pass: no new procedures, no inline SQL in application code |
| **TENANT ISOLATION** | Pass: unchanged; each test business is its own tenant |
| **THEME / LOCALISATION COMPLIANCE** | Pass: English/light and French/dark in the browser, axe clean |
| **INDUSTRY INDEPENDENCE** | Pass: the industry exists only as data |
| **KNOWN ISSUES** | See below |
| **NEXT PHASE** | Phase 15: Security and production readiness, after review |

### Phase 14 notes and known limitations

* Diary cards do not yet use the template's `display.appointmentLabel` or `showInDiary` fields (all templates); the
  band name is stored but not on the card. Generic diary presentation work, not needed by the spec's requirements.
* With optional staff, "Room with sound engineer" is booked without an engineer when the engineer is busy and was
  not named. That is the generic meaning of Optional; a business can make staff Required.
* The allow-list test needs git history; in a copy without it the test reports itself skipped.

## Phase 13 completion report (spec §45)

| | |
|---|---|
| **PHASE** | 13: Dashboards and administration |
| **STATUS** | Complete, pending review |
| **IMPLEMENTED** | **Business dashboard** from real data only: today's, remaining, completed, upcoming, pending and cancelled counts; today's list; pending appointments with one-click confirm; staff today with working and booked minutes and utilisation; recent activity; SMS balance. **Platform administration** (`/admin`, PlatformAdministrator role, granted with `Booker.DbMigrate --grant-platform-admin`): statistics; businesses (search, review, members, entitlement overrides, SMS credit adjustment with reason); business categories and industries (activate/deactivate); templates and versions (upload, validate, publish, retire, export); plans and entitlements (visibility, order, default, recommended, feature values) taking effect without a restart; plan prices and SMS packages and prices per currency, old prices kept as legacy; transactions; Stripe webhook and notification failures with requeue; audit log. Every admin change is audited with actor kind PlatformAdmin. English and French (231 new strings) |
| **DATABASE OBJECTS CREATED** | Migration `0012_Administration.sql` (audit actor kind PlatformAdmin, 4 indexes); 22 procedures (DATABASE §7); the two Stripe-id sync procedures no longer overwrite an admin-set price |
| **FILES CREATED OR MODIFIED** | Application: `Dashboard/`, `Administration/`, entitlement cache eviction, template catalogue eviction. Infrastructure: `DashboardRepository`, `AdministrationRepository`, `KbProcedures`. Web: `AppController` dashboard, `AdminControllerBase`, `AdminController`, `AdminCatalogController`, `AdminPricingController`, `AdminOperationsController`, `Views/Admin/*`, `_AdminLayout`, `_AdminAuditTable`, dashboard view, CSS, resources. Migrator: `--grant-platform-admin`. Tests: `DashboardTests`, `AdministrationWebTests`, `Phase13AdministrationTests`. Docs: ADMINISTRATION.md, DECISIONS ADR-092 to 096, DATABASE, ARCHITECTURE §11.2, TEST_RESULTS, PROGRESS |
| **TESTS EXECUTED** | 683: unit 349 (including 20 Node tests run as one), architecture 45, integration 236, end-to-end 33. All passed |
| **BUILD RESULT** | Succeeded, 0 warnings |
| **ARCHITECTURAL COMPLIANCE** | Pass: the engine is unchanged; pricing, templates and entitlements are managed as data with no code change |
| **STORED PROCEDURE COMPLIANCE** | Pass: 22 new `KB_SP_` procedures, no inline SQL in application code; catalogue and files agree |
| **TENANT ISOLATION** | Pass: the dashboard reads one business only; admin pages need the platform role and are refused to business users (tests) |
| **THEME / LOCALISATION COMPLIANCE** | Pass: English and French; dashboard and admin pages tested in light and dark, desktop and phone, with axe |
| **INDUSTRY INDEPENDENCE** | Pass: industries and templates are managed as configuration |
| **KNOWN ISSUES** | See below |
| **NEXT PHASE** | Phase 14: New industry acceptance test |

### Phase 13 notes and known limitations

* The first platform administrator is granted from the command line (`--grant-platform-admin <email>`); there is
  no self-service grant screen by design.
* Admin-added prices need a matching Stripe price created by Tim in the Stripe dashboard; Booker stores the id only.
* Statistics are simple totals and counts; no charts.
* Live Twilio and Stripe test-mode runs are still pending credentials.

## Phase 12 completion report (spec §45)

| | |
|---|---|
| **PHASE** | 12: SMS reminders |
| **STATUS** | Complete, pending review; live Twilio and Stripe test-mode runs pending credentials |
| **IMPLEMENTED** | **Segment calculator** (GSM-7 with the extension table, UCS-2, French against the official table, concatenation without splitting pairs) and a **live preview** of characters, encoding, segments and credits. **Messages**: confirmation, reminder, "moved" and cancellation in English and French, each off until the business switches it on; reminder times (defaults 24 h and 2 h, up to five); wording overrides with a reset; optional sender id; customer consent and language. **Scheduling** from outbox events and a 48-hour set-based reminder planner, deduplicated by idempotency keys that include the start time; obsolete reminders withdrawn; nothing stale ever sent; everything re-checked just before sending. **Dispatch**: credits held before submission, consumed on acceptance, returned on refusal or outage (retried with backoff), never submitted twice after a crash; statuses Pending to Delivered/Failed/Undelivered from signed callbacks or status checks; billed segments settled (Twilio `failed` not charged, `undelivered` charged and not refunded); STOP opts the customer out. **Twilio** adapter over HTTP (smart encoding off, signature-checked callbacks) chosen by configuration; an in-memory provider otherwise. **Low balance**: thresholds 50/20/0 editable, one email per threshold until a top-up re-arms it, a dashboard warning, one "messages not sent" email a day at most; no credits used for alerts. **Automatic top-up**: off by default, card saved with setup-mode Checkout, explicit recorded authorisation, monthly count and spending limits, one in flight, charged off-session, credited only from `payment_intent.succeeded`, paused and owners emailed on decline. **Generic queue** for SMS and business emails (spec §30) in SQL Server through `KB_SP_` procedures. `/app/sms/settings` page and navigation; English and French (89 new strings) |
| **DATABASE OBJECTS CREATED** | Migration `0011_Sms_Notifications.sql` (7 tables: `KB_SmsSettings`, `KB_SmsReminderRules`, `KB_SmsBalanceNotifications`, `KB_NotificationTemplates`, `KB_NotificationQueue`, `KB_SmsMessages`, `KB_SmsDeliveryEvents`; index `UX_KB_SmsCreditPurchases_OneAutoPending`; backfill); seed `009_NotificationTemplates.sql`; 29 procedures (listed in DATABASE §7); `KB_SP_Tenant_Create` now creates the SMS settings, rules and thresholds |
| **FILES CREATED OR MODIFIED** | Domain: `Messaging/SmsSegmentCalculator`, `Messaging/PhoneNumbers`. Application: `Notifications/` (models and ports, `NotificationDispatcher`, `SmsAutomationService`, `SmsSettingsService`, `SmsMessageFormatter`), Stripe ports for setup Checkout and off-session payments, webhook routing, DI. Infrastructure: `NotificationRepository`, `Sms/TwilioSmsProvider`, `Sms/DevelopmentSmsProvider`, `StripeGateway`, `KbProcedures`, DI. Web: `SmsSettingsController`, `SmsCallbacksController`, `NotificationWorker`, `Views/SmsSettings/Index`, `_SmsLowBalance`, dashboard, navigation, `sms-preview.js`, resources. Tests: `SmsSegmentCalculatorTests`, `SmsMessagingTests`, `SmsNotificationTests`, `SmsSettingsWebTests`, `Phase12SmsMessagesTests`, `sms-preview.test.mjs`, `FakeSmsProvider`, `FakeStripe`, `BookerWebFactory`. Docs: DECISIONS ADR-085 to 091, SMS §5–§9, DATABASE §4.11 and §7, ARCHITECTURE §11, STRIPE_TESTING §7–§8, TEST_RESULTS, PROGRESS |
| **TESTS EXECUTED** | 650: unit 349 (including 20 Node tests run as one), architecture 45, integration 227, end-to-end 29. All passed. Live Twilio and Stripe: not executed (no credentials) |
| **BUILD RESULT** | Succeeded, 0 warnings |
| **ARCHITECTURAL COMPLIANCE** | Pass: the engine is unchanged and never mentions SMS, payments or plans (architecture tests); messaging reads outbox events and appointment rows only; Twilio and Stripe stay behind ports; no industry-specific logic |
| **STORED PROCEDURE COMPLIANCE** | Pass: 29 new `KB_SP_` procedures, no inline SQL in application code (test-only SQL stays in tests); catalogue and files agree (`DatabaseConventionTests`) |
| **TENANT ISOLATION** | Pass: every row and key carries the tenant; screens take it from the server; callbacks and webhooks resolve the business from ids Booker stored; another business's queue items, history and rules are out of reach (`SmsNotificationTests`) |
| **THEME / LOCALISATION COMPLIANCE** | Pass: every string and default message in English and French; the settings page and dashboard tested in English/light and French/dark, desktop and phone, with axe |
| **INDUSTRY INDEPENDENCE** | Pass: messages are about appointments only; nothing refers to an industry |
| **KNOWN ISSUES** | See below |
| **NEXT PHASE** | Phase 13: Dashboards and administration, after review |

### Phase 12 notes and known limitations

* **Live Twilio and Stripe test mode have not been run.** Twilio needs `Sms__Twilio__*` secrets, a public
  `Notifications__PublicBaseUrl` for callbacks and `api.twilio.com` allowed; Stripe needs a `sk_test_…` key.
  [STRIPE_TESTING.md](STRIPE_TESTING.md) §7–§8.
* Messages have no `{ManageLink}` token yet, and customers get SMS only (the queue already supports email).
* Phone numbers without a country code are read as UK or French from the business's language.
* The 24-hour reminder is only planned when the appointment is booked more than 12 hours ahead (the stale rule).
* Twilio's message API has no idempotency key; a worker that dies mid-submission fails that message instead of
  risking a duplicate.
* No admin view of messages, failures or provider variance until Phase 13.

## Phase 11 completion report (spec §45)

| | |
|---|---|
| **PHASE** | 11: SMS credit wallet |
| **STATUS** | Complete, pending review; live test-mode run pending a Stripe test key |
| **IMPLEMENTED** | One wallet per business with an append-only ledger. Reserve, consume, release, usage settlement (fewer or more segments billed, extra beyond the balance absorbed), audited admin adjustments, history, reconciliation, expiry of unused holds. Every change is one procedure that locks the wallet, checks an idempotency key and writes the ledger and balances together (53001 insufficient, 53002 same key with another payload). Packages and prices from the database (seeded with the spec's six GBP packages, Sms250 recommended), price per credit and saving shown. **Purchases** (`/app/sms`, permission `Sms.Purchase`, every plan): Stripe Checkout on the platform account with the package's own Stripe price and the business's existing Stripe customer; credits added only from a verified webhook whose re-fetched session is paid with exactly the right amount and currency, once; expiry and failed asynchronous payments close the purchase; refunds remove credits as far as the balance allows and record the shortfall. A waiting page polls until the credits arrive. Balance, purchases and credit history. `SmsWalletWorker` returns expired holds every minute and reconciles every six hours. English and French (58 new strings), light, dark and system themes |
| **DATABASE OBJECTS CREATED** | Migration `0010_Sms_Credit_Wallet.sql` (6 tables: `KB_SmsCreditPackages`, `KB_SmsCreditPackagePrices`, `KB_SmsWallets` with backfill, `KB_SmsCreditTransactions` with trigger `KB_TR_SmsCreditTransactions_AppendOnly`, `KB_SmsCreditPurchases`, `KB_SmsCreditReservations`); seed `008_SmsCreditPackages.sql`; 18 procedures (`KB_SP_SmsWallet_*` 9, `KB_SP_SmsCreditPackage_ListAvailable`, `KB_SP_SmsCreditPackagePrice_SetStripeIds`, `KB_SP_SmsCreditPurchase_*` 7); `KB_SP_Tenant_Create` now creates the wallet |
| **FILES CREATED OR MODIFIED** | Domain: `InsufficientSmsCreditException`, `IdempotencyConflictException`. Application: `Sms/` (models, `ISmsWalletRepository`, `SmsWalletService`, `SmsCreditService`, `SmsOptions`), `ICreditPurchaseGateway` and checkout amount on `StripeCheckoutSnapshot`, `BillingService.EnsureCustomerAsync`, webhook routing, DI. Infrastructure: `SmsWalletRepository`, `KbProcedures`, `SqlErrorTranslator`, `StripeGateway` (credit Checkout, charges, session amount), DI. Web: `SmsCreditsController`, `Views/SmsCredits/Index`, navigation, `SmsWalletWorker`, `StripePriceSync` (`Sms:Prices`), `Money.Format` decimals, resources. Tests: `SmsWalletTests`, `SmsCreditPurchaseTests`, `SmsCreditUnitTests`, `Phase11SmsCreditsTests`, `FakeStripe`, `BookerWebFactory`. Docs: DECISIONS ADR-080 to 084, SMS §3.2, DATABASE §4.11 and §7, ARCHITECTURE §11, PRICING §7, STRIPE_TESTING §6, TEST_RESULTS, PROGRESS |
| **TESTS EXECUTED** | 577: unit 301 (including 17 Node tests run as one), architecture 45, integration 204, end-to-end 27. All passed. Stripe CLI test-mode run: not executed (no key yet) |
| **BUILD RESULT** | Succeeded, 0 warnings |
| **ARCHITECTURAL COMPLIANCE** | Pass: Stripe stays behind ports; no plan names in code; the engine is unchanged and never mentions SMS or payments (architecture tests); SMS credits do not depend on the plan |
| **STORED PROCEDURE COMPLIANCE** | Pass: 18 new `KB_SP_` procedures, no inline SQL in application code; catalogue and files agree (`DatabaseConventionTests`) |
| **TENANT ISOLATION** | Pass: the tenant is on every key; purchases resolve the business from the Checkout session or payment intent Booker stored, never from the payload; another business's reservation is not found and its purchase is a 404 (`SmsWalletTests`, `SmsCreditPurchaseTests`) |
| **THEME / LOCALISATION COMPLIANCE** | Pass: every string in English and French; the SMS credits page tested in English/light and French/dark, desktop and phone, with axe |
| **INDUSTRY INDEPENDENCE** | Pass: nothing in the wallet or packages refers to an industry |
| **KNOWN ISSUES** | See below |
| **NEXT PHASE** | Phase 12: SMS reminders, after review |

### Phase 11 notes and known limitations

* **Live Stripe test mode has not been run** (Phases 10 and 11). It needs a `sk_test_…` key saved as an
  environment secret; [STRIPE_TESTING.md](STRIPE_TESTING.md) §6 lists the SMS steps.
* Packages, prices and adjustments have no admin screen yet (Phase 13). Prices are rows in
  `KB_SmsCreditPackagePrices`; adjustments go through `SmsWalletService.AdjustAsync`.
* Only GBP prices are seeded; EUR businesses see no packages until EUR prices and Stripe prices exist (P1).
* Nothing reserves credits yet: Phase 12 sends messages and uses `Reserve`/`Consume`/`Release`/`SettleUsage`.
* The `SmsBalanceChanged` outbox event and low-balance alerts come with Phase 12, as does automatic top-up (the
  `AutoTopUp` ledger kind and `IsAutomatic` purchases are ready for it).
* Wallet mismatches found by the worker are logged as critical; there is no admin view until Phase 13.

## Phase 10 completion report (spec §45)

| | |
|---|---|
| **PHASE** | 10: Stripe commerce |
| **STATUS** | Complete, pending review; live test-mode run pending keys and network access |
| **IMPLEMENTED** | Stripe ports in Application with one Stripe.net gateway (idempotency keys from Booker ids; errors without customer data). Two webhook endpoints with per-endpoint signature and timestamp checks, an inbox of event identities (no payloads), a signalled worker that re-fetches objects and applies them idempotently, retries with backoff and sets events aside as Dead. **Billing** (`/app/billing`): Checkout for a new subscription, the Customer Portal for upgrades, downgrades, interval, card and cancellation, a waiting page that polls until the webhook arrives, grace periods for `past_due`, downgrade remediation on plan change or cancellation, invoice history. Price ids from configuration, legacy prices still mapped. **Customer payments** (`/app/payments`): Stripe Connect (Standard) onboarding with a capability check; the template's deposit policy (none, fixed, percent, full) editable where the template allows; paid public bookings held, charged on the business's own account (direct charge, platform fee default 0), confirmed only by the verified webhook, released on cancel, expiry or the end of the hold, late payments refunded automatically; payment history; partial and full refunds with an over-refund guard, and dashboard refunds reconciled. CSP `form-action` allows Stripe's hosted pages. English and French (about 120 new strings), light, dark and system themes |
| **DATABASE OBJECTS CREATED** | Migration `0009_Stripe_Commerce.sql` (7 tables: `KB_StripeCustomers`, `KB_ConnectedStripeAccounts`, `KB_StripeWebhookEvents`, `KB_PaymentCheckouts`, `KB_AppointmentPayments`, `KB_PaymentRefunds`, `KB_BillingInvoices`); 27 procedures (`KB_SP_StripeWebhookEvent_*` 4, `KB_SP_StripeCustomer_*` 2, `KB_SP_ConnectedAccount_*` 3, `KB_SP_TenantSubscription_ApplyStripe`, `KB_SP_BillingInvoice_*` 2, `KB_SP_SubscriptionPlanPrice_*` 2, `KB_SP_PaymentCheckout_*` 7, `KB_SP_AppointmentPayment_*` 2, `KB_SP_PaymentRefund_*` 4) |
| **FILES CREATED OR MODIFIED** | Application: `Payments/` (ports, models, `BillingService`, `CustomerPaymentService`, `StripeWebhookProcessor`), DI, `PublicBookingService` (paid bookings). Infrastructure: `Stripe/StripeGateway`, `Stripe/StripeWebhookVerifier`, `PaymentRepository`, `KbProcedures`, DI, Stripe.net package. Web: `BillingController`, `PaymentsController`, `StripeWebhooksController`, `PublicBookingController` (payment return and status), `StripeWorker`, `StripePriceSync`, `AppUrl`, security headers, views `Billing/Index`, `Payments/Index`, `Payments/Detail`, `PublicBooking/Payment`, review step, navigation, plan page link, `poll.js`, styles, resources. Tests: `FakeStripe`, `StripeTestKit`, `StripeBillingTests`, `StripePaymentTests`, `StripeUnitTests`, `Phase10StripeTests`, `poll.test.mjs`, architecture checks; the web factory runs with Stripe on and test-only placeholder settings. Docs: DECISIONS ADR-074 to 079 (ADR-017 accepted), ARCHITECTURE §10, DATABASE §4.10 and §7, PRICING §5, new STRIPE_TESTING, TEST_RESULTS, PROGRESS |
| **TESTS EXECUTED** | 554: unit 297 (including 17 Node tests run as one), architecture 45, integration 187, end-to-end 25. All passed. Stripe CLI test-mode run: not executed (no keys, host not allowed) |
| **BUILD RESULT** | Succeeded, 0 warnings |
| **ARCHITECTURAL COMPLIANCE** | Pass: Stripe only behind ports (Domain and Application do not reference Stripe.net, architecture test); no plan names in code; the engine is unchanged and still never mentions payments (architecture test); payments drive it only through its existing hold, confirm and release operations |
| **STORED PROCEDURE COMPLIANCE** | Pass: 27 new `KB_SP_` procedures, no inline SQL in application code; catalogue and files agree (`DatabaseConventionTests`) |
| **TENANT ISOLATION** | Pass: webhook objects are resolved to a business from Stripe ids stored by Booker (customer, account, payment intent), never from the payload; every screen takes the tenant from the server; another business's payment is a 404 and cannot be refunded (`StripePaymentTests`) |
| **THEME / LOCALISATION COMPLIANCE** | Pass: every string in English and French; billing, payments, the review step and the payment return page tested in English/light and French/dark, desktop and phone, with axe |
| **INDUSTRY INDEPENDENCE** | Pass: deposits are the template's `Deposits` capability and its overridable paths; nothing names an industry; tested with a tailoring business (fittings template) |
| **KNOWN ISSUES** | See below |
| **NEXT PHASE** | Phase 11: SMS credit wallet, after review |

### Phase 10 notes and known limitations

* **Live Stripe test mode has not been run.** This workspace has no Stripe test keys and cannot reach
  `api.stripe.com`. Every flow is tested end to end against `FakeStripe`, which signs webhooks as Stripe does;
  the Stripe CLI steps in [STRIPE_TESTING.md](STRIPE_TESTING.md) should be run once keys are available.
* The Customer Portal's plan-change and proration rules are set in the Stripe dashboard (test and live).
* Payments for group sessions are not offered yet: the public page says payment is unavailable.
* Only the fittings and studio templates let businesses choose their deposit; the salon template keeps none.
  Letting salons choose needs a new template version (ADR-077).
* Events set aside as `Dead` are visible only in the database until the Phase 13 admin area.
* Returning from Stripe's cancel link is a GET that cancels a pending payment; it only acts on the signed payment
  token Booker issued, and a payment already completed is left for the webhook.

## Phase 9 completion report (spec §45)

| | |
|---|---|
| **PHASE** | 9: Subscription entitlements |
| **STATUS** | Complete, pending review (stacked on the Phase 8 pull request) |
| **IMPLEMENTED** | Plans, prices, features, plan values and per-business overrides as data; every new business starts on Free. `ISubscriptionEntitlementService` (cached, evicted on change) and `SubscriptionService` (plan changes, overrides, public plans). Capabilities a plan does not include are switched off before the engine sees the configuration (`EntitlementCapabilityFilter`, with the resource-as-column exception). Monthly appointment allowance counted atomically in the booking transaction (`MonthlyAppointmentQuotaGuard`). Staff, location and resource limits enforced in the procedures under a tenant lock. Downgrades keep all data and make the extra staff and resources not bookable (Tim's choice). Grace periods and cancellations fall back to Free. Public `/pricing` page (monthly/annual, comparison table), owner `/app/plan` page (plan, status, usage, included features), dashboard usage card, limit hints on the staff, resource and location lists, upgrade prompts. Day and week diary views only without `AllDiaryViews`; no public booking page without `PublicOnlineBooking`. English and French (92 new strings), light, dark and system themes |
| **DATABASE OBJECTS CREATED** | Migration `0008_Subscription_Entitlements.sql` (8 tables); seed `007_SubscriptionPlans.sql`; functions `KB_FN_TenantCurrentPlan`, `KB_FN_TenantEntitlements`, `KB_FN_TenantLimitUsage`; 9 procedures (`KB_SP_Entitlement_ListForTenant`, `KB_SP_SubscriptionPlan_ListPublic`, `KB_SP_SubscriptionUsage_Consume`, `KB_SP_SubscriptionUsage_GetSummary`, `KB_SP_SubscriptionLimit_Ensure`, `KB_SP_SubscriptionLimit_Remediate`, `KB_SP_TenantSubscription_ChangePlan`, `KB_SP_TenantEntitlementOverride_Save`, `KB_SP_TenantEntitlementOverride_Delete`); `KB_SP_Tenant_Create` and the staff, location and resource create/update procedures changed |
| **FILES CREATED OR MODIFIED** | Application: `Entitlements/` (models, service, capability filter, quota guard, subscription service), DI, `PublicBookingService`; engine `BookingCommandContext.FromStatusCode` and `AppointmentBookingService.SetStatusAsync` (ADR-069). Infrastructure: `SubscriptionRepository`, `KbProcedures`, `SqlErrorTranslator` (52001). Web: `PlanController`, `HomeController.Pricing`, `PlanViewModels`, views `Plan/Index`, `Home/Pricing`, `_PlanLimits`, `_PlanLimitHint`, dashboard, diary (views and feed), onboarding, layouts, styles, tokens, resources; `StaffPageModel.NewTimeOff` not validated with the staff form (existing bug). Tests: `SubscriptionEntitlementTests`, `SubscriptionWebTests`, `EntitlementUnitTests`, `Phase9PlansTests`, architecture checks; `TestData` puts test businesses on Professional unless a plan is given. Docs: DECISIONS ADR-067 to 073, ENGINE_FREEZE_REVIEW, ARCHITECTURE §9, DATABASE §4.9 and §6, PRICING, TEST_RESULTS, PROGRESS |
| **TESTS EXECUTED** | 521: unit 282 (including 15 Node tests run as one), architecture 43, integration 173, end-to-end 23. All passed |
| **BUILD RESULT** | Succeeded, 0 warnings |
| **ARCHITECTURAL COMPLIANCE** | Pass: plan restrictions are enforced on the server (procedures, guard, capability filter, controllers); no plan names in code (architecture test); the engine has no subscription branches and its one change has an ADR, tests and a freeze-review entry |
| **STORED PROCEDURE COMPLIANCE** | Pass: new `KB_SP_`/`KB_FN_` objects, no inline SQL; catalogue and files agree (`DatabaseConventionTests`) |
| **TENANT ISOLATION** | Pass: every procedure takes the tenant id from the server; usage, overrides and subscriptions are keyed by tenant |
| **THEME / LOCALISATION COMPLIANCE** | Pass: every string in English and French; pricing and plan pages tested in English/light and French/dark, desktop and phone, with axe |
| **INDUSTRY INDEPENDENCE** | Pass: plans act only through features and capabilities, so any industry gets the same rules; tested with a yoga studio and a photographer's studio |
| **KNOWN ISSUES** | See below |
| **NEXT PHASE** | Phase 10: Stripe commerce, after review |

### Phase 9 notes and known limitations

* Upgrading and paying online come with Stripe in Phase 10; the plan page says so and links to pricing.
* When a grace period ends, entitlements fall back at once, but making extra staff and resources not bookable
  runs on the next plan change; Phase 10's webhooks and jobs will run it then too (ADR-072).
* Prices are seeded in GBP only; EUR prices wait for P1.
* There is no admin screen for overrides yet (platform administration, Phase 13); they are set through
  `SubscriptionService`.
* The Phase 3 new-staff form bug found by the new web test is fixed here.

## Phase 8 completion report (spec §45)

| | |
|---|---|
| **PHASE** | 8: Public online booking |
| **STATUS** | Complete, pending review |
| **IMPLEMENTED** | `/book/{slug}`: a public booking page per business with the steps of its template (service or class, staff, resource, duration, time, places, recipient, details, review), each choice offered only when it applies and answered automatically when there is one option. Times found through the engine for up to 14 days at a time with earlier/later navigation; group services list scheduled sessions with places left. Customer details with address (when the business works at the customer's premises) and the template's public appointment fields. Review page priced by the server, agreement and privacy notice, confirmation. Manage link (signed token) showing the booking and allowing cancellation within the business's notice. Bookings needing a deposit are refused until Phase 10. Rate limits, honeypot, time-to-submit check, antiforgery, `noindex`. English and French (75 new strings), light, dark and system themes |
| **DATABASE OBJECTS CREATED** | Migration `0007_Public_Booking.sql` (`KB_ServiceRecipients.CreatedByUserId` nullable); procedures `KB_SP_Tenant_GetPublicProfileBySlug`, `KB_SP_Customer_SavePublic`, `KB_SP_Appointment_ListPublicSessions` |
| **FILES CREATED OR MODIFIED** | Application: `PublicBooking/PublicBookingService`, `PublicBookingModels`; engine `AvailabilityService`, `BookingPlanner`, `BookingRulesService` (probe, ADR-062). Infrastructure: `PublicBookingRepository`, `KbProcedures`. Web: `PublicBookingController`, `PublicBookingViewModels`, `CustomFieldReader` (shared with the management forms), views `PublicBooking/Index`, `Manage`, `_PublicChoiceFields`, `_PublicDetailsFields`, `_PublicBookingLayout`, rate-limit policies, styles, resources. Tests: `PublicBookingTests`, `PublicBookingWebTests`, `PublicBusinessSetup`, `Phase8PublicBookingTests`, a probe unit test. Docs: DECISIONS ADR-061 to 066, ENGINE_FREEZE_REVIEW, ARCHITECTURE, DATABASE, TEST_RESULTS, PROGRESS |
| **TESTS EXECUTED** | 487: unit 264 (including 15 Node tests run as one), architecture 42, integration 160, end-to-end 21. All passed |
| **BUILD RESULT** | Succeeded, 0 warnings |
| **ARCHITECTURAL COMPLIANCE** | Pass: stored procedures only, no inline SQL; one generic controller and service; the engine change has an ADR, tests and a freeze-review log entry |
| **STORED PROCEDURE COMPLIANCE** | Pass: three new `KB_SP_` procedures with `SET NOCOUNT ON`, schema-qualified names, tenant id on every call; catalogue and files agree (`DatabaseConventionTests`) |
| **TENANT ISOLATION** | Pass: the tenant comes from the slug on the server; only public ids reach the page; another business's service ids, bookings and manage tokens are refused (`PublicBookingTests`, `PublicBookingWebTests`) |
| **THEME / LOCALISATION COMPLIANCE** | Pass: every string in English and French; the booking flow tested in English/light and French/dark, desktop and phone, with axe on every step |
| **INDUSTRY INDEPENDENCE** | Pass (acceptance): one industry of each of the 12 templates finds times and books online through the same `PublicBookingService` and engine; specific tests for a salon (staff choice), yoga studio (joining a class with several places), photographer's studio (room and hours, price per hour recalculated), plumber (address and service area) |
| **KNOWN ISSUES** | See below |
| **NEXT PHASE** | Phase 9: Subscription entitlements, after review |

### Phase 8 notes and known limitations

* Paid bookings: a booking whose deposit is above zero cannot be confirmed online until Stripe (Phase 10); the
  review page says so (ADR-063). Templates with deposits default to none.
* Subscription limits on public booking (spec §18) arrive with entitlements in Phase 9 (done: ADR-067, ADR-068, ADR-073).
* The confirmation and manage link are shown on screen; emailing them comes with notifications (Phase 12).
  The Data Protection key ring must be persisted and shared in production (Phase 15) for links to keep working.
* For mobile businesses the times shown before the address is known are not filtered by service area; an
  address outside every area is refused on confirmation (ADR-062).
* Group services are booked by joining sessions the business has scheduled; customers cannot create a session.
* Only one service per online booking; several services in one visit stay a diary feature for now.
* A customer row can be created and then left without a booking if the booking is refused at the last moment.
* The first browser run found outline buttons and links below 4.5:1 contrast on the booking page in both themes;
  they now use the emphasis text tones.

## Phase 7 completion report (spec §45)

| | |
|---|---|
| **PHASE** | 7: Industry catalogue |
| **STATUS** | Complete, merged (PR #9) |
| **IMPLEMENTED** | Ten new platform templates, so every one of the 12 categories has one (TEMPLATE_SCHEMA §7 "as built"): `health.clinical`, `therapy.counselling`, `coaching.personal`, `classes.group`, `professional.consultation`, `mobile.onsite`, `workshop.repairs`, `property.viewings`, `studio.creative`, `fittings.personal`, each with diary layout, capabilities and parameters, booking rules, resource types, default services with requirements, fields, job stages where used, public booking steps, display and palette, terminology and translations in English and French, and overridable settings. 51 new industries (64 in total, 4–8 per category, all of spec §12) with English and French names. Category descriptions in English and French. Public `/industries` page built from the catalogue and the templates (categories, industries, what each template switches on, the words its diary uses), linked from the marketing header and footer |
| **DATABASE OBJECTS CREATED** | None. Seed data only: `seed/005_Industries.sql` (51 industries and 102 names), `seed/003_BusinessCategories.sql` (24 category descriptions), 10 files in `seed/templates/` |
| **FILES CREATED OR MODIFIED** | Templates and seeds above; `IndustryCatalogueReader`, `HomeController.Industries`, `Views/Home/Industries.cshtml`, marketing layout links, `CatalogueCategory` model, styles, 33 English and French strings; tests (`SeedTemplateTests`, `IndustryCatalogueTests`, `Phase7IndustriesTests`, wider industry-term check); docs (TEMPLATE_SCHEMA, DECISIONS ADR-058 to 060, DATABASE, TEST_RESULTS, PROGRESS) |
| **TESTS EXECUTED** | 459: unit 263 (including 15 Node tests run as one), architecture 42, integration 135, end-to-end 19. All passed |
| **BUILD RESULT** | Succeeded, 0 warnings |
| **ARCHITECTURAL COMPLIANCE** | Pass: no code in Domain, Application, Infrastructure or the database changed; no inline SQL |
| **STORED PROCEDURE COMPLIANCE** | Pass: unchanged |
| **TENANT ISOLATION** | Pass: unchanged; existing isolation tests pass |
| **THEME / LOCALISATION COMPLIANCE** | Pass: every template validates for en-GB and fr-FR; `/industries` tested in English and French, light and dark, desktop and phone, with axe |
| **INDUSTRY INDEPENDENCE** | Pass (acceptance): one industry of each of the 12 templates books every default service through the same `AppointmentBookingService` with its own configuration (`IndustryCatalogueTests`); `IndustryIndependenceTests` read the 64 industry and 12 template codes from the seed files and find none in code; the engine industry-term list now also covers the new industries; the diff touches no engine file |
| **KNOWN ISSUES** | See below |
| **NEXT PHASE** | Phase 8: Public online booking, after review |

### Phase 7 notes and known limitations

* One template per category. Industries in a category share its template and differ only by name; a business
  renames terms (for example "Patient" to "Animal" for a vet, or "Vehicle or item" to "Vehicle" for a garage)
  and adjusts overridable settings. Per-industry terminology (`KB_IndustryTerminology`) exists in the schema
  but is not seeded yet.
* Templates that take deposits (salon, studio, fittings) default to no deposit until online payment
  (Stripe, Phase 10) is built; the business sets the amount.
* The healthcare template is for booking only: its fields are administrative (referral, insurer, reason for
  visit). It holds no diagnosis, treatment record or prescription, and the marketing copy says so.
* Public booking steps are stored and validated but the public booking pages come in Phase 8.
* The test-only rehearsal-rooms template (industry 9901) stays in the test database for the diary tests.

## Phase 6 completion report (spec §45)

| | |
|---|---|
| **PHASE** | 6: Advanced booking |
| **STATUS** | Complete, merged (PR #8) |
| **IMPLEMENTED** | Recurrence (daily, weekly on chosen days, fortnightly, monthly; count, end date or term; conflicts reported and skipped or booked at another time; "this and following" changes and cancellations; horizon job); group sessions with attendees, attendance and places; waiting lists for a session or a service and time, offered on cancellation or attendee removal, accepted through the engine, expiring and passing on; several services per booking, back to back or side by side; session packages (set up, sold in person, redeemed per attendee, returned on cancellation); travel time per service area; service areas by postcode prefix with their staff; resource combinations; linked appointments (follow-up, collection); terms and seasons. Diary editor: extra services, package, repeat, "this and following", series conflicts, attendees with attendance and packages, add to waiting list, waiting-list actions, links and "book follow-up". Set-up screens for packages, service areas, terms and combinations, and packages on the customer page, each only when its capability is on. Background worker for holds, offers and series |
| **DATABASE OBJECTS CREATED** | Migration `0006_Advanced_Booking.sql` (13 tables, 3 columns, table type `KB_TT_Text`); 29 procedures (151 in total), 4 changed. See DATABASE §4.8 |
| **FILES CREATED OR MODIFIED** | `RecurrencePattern` (Domain); `RecurrenceService`, `WaitingListService`, `PackageService`, `AppointmentExtrasService` (with `BookingMaintenanceService`), guards, models, `UnitOfWorkExtensions`; engine changes in `BookingPlanner`, `BookingRequirements`, `ResourceAllocationService`, `AppointmentBookingService`, `BookingRulesService`, `BookingConfiguration`, `CapabilityCatalog`; repositories and `KbProcedures`; `DiaryController(.Extras)`, `BookingSetupController`, `CustomersController`, `BookingMaintenanceWorker`; views (diary editor, four set-up screens, customer packages, navigation); `editor.js`, new `extras.js`, `diary.js`; styles; 161 English and French strings; tests; docs (DECISIONS ADR-051 to 057, DATABASE, ARCHITECTURE, TEMPLATE_SCHEMA, ENGINE_FREEZE_REVIEW, TEST_RESULTS, PROGRESS) |
| **TESTS EXECUTED** | 431: unit 250 (including 15 Node tests run as one), architecture 42, integration 122, end-to-end 17. All passed |
| **BUILD RESULT** | Succeeded, 0 warnings |
| **ARCHITECTURAL COMPLIANCE** | Pass: no inline SQL; every capability on and off through configuration only; engine changes recorded under freeze control |
| **STORED PROCEDURE COMPLIANCE** | Pass: tenant-scoped (except the two platform job procedures, which return the tenant with each row), catalogued, no dynamic SQL |
| **TENANT ISOLATION** | Pass: every new procedure checks ids against the tenant; existing isolation tests pass |
| **THEME / LOCALISATION COMPLIANCE** | Pass: new strings in English and French (parity test); end-to-end in light and dark with axe |
| **INDUSTRY INDEPENDENCE** | Pass: the same code serves a tutor (recurrence, packages, terms), classes (capacity, waiting list, attendance), mobile staff (areas) and rooms (combinations), configured only |
| **REQUIRED TESTS** | Recurrence across DST in London and Paris; capacity concurrency; waiting-list offer on cancellation; package balance under concurrency: all present and passing (TEST_RESULTS) |
| **KNOWN ISSUES** | See below |
| **NEXT PHASE** | Phase 7: Industry catalogue, after review |

### Phase 6 notes and known limitations

* Waiting-list offers do not hold places: whoever books first gets them, and accepting can then fail. Offers
  are not sent to customers yet (email and SMS in Phase 12); staff see and act on them in the editor.
* Packages are sold and paid in person; online purchase comes with Stripe (Phase 10). A package used when
  booking a series pays for the first occurrence only.
* "This and following" moves this occurrence and splits the series in one transaction; the new series'
  occurrences are then created one by one, like any series. Dragging in the diary moves one occurrence only.
* Terms constrain recurrence only (a series stops at the end of term); they don't block bookings outside term.
* Parallel services are served by the same staff team; different people for services at the same time would
  need a separate booking.
* A party size for combinations comes from an appointment field that counts attendees (templates set it; the
  field editor can't yet).
* The background worker runs in the web host every five minutes; with several instances it runs on each (safe,
  see ADR-053) until Phase 15 decides the hosting.
* There is no waiting-list overview screen yet; waiting lists are managed from each session in the diary.

## Phase 5 completion report (spec §45)

| | |
|---|---|
| **PHASE** | 5: Universal diary interface |
| **STATUS** | Complete, pending review |
| **IMPLEMENTED** | `/app/diary` with day, week, month and list (agenda) views; staff columns, resource columns or one column, switchable where the business uses both; date navigation, today, date picker; filters by location, staff, resource, service and status; shading for working hours, breaks, time off, closures and opening hours; preparation and clean-up buffers; current-time line; colour by service and style by status; tooltips (with the same text on the element for screen readers); midnight-crossing appointments split across days; side-by-side overlaps; click an empty slot to book; drag to move, drag the bottom edge to resize, drag to another column to reassign, all re-checked by the server, with the appointment put back and a localised reason when refused; keyboard moves and resizes (Alt + arrows) announced to screen readers; touch drag after a long press; on phones the template's phone view (list by default) with large touch targets; editor in an offcanvas panel (customer search, service, staff, resource, location, date, time, length, status, notes, the business's appointment fields, "book outside hours", cancel with confirmation); English and French; light and dark |
| **DATABASE OBJECTS CREATED** | `KB_SP_Appointment_ListForDiary` (122 procedures). No migration |
| **FILES CREATED OR MODIFIED** | `database/stored-procedures/KB_SP_Appointment_ListForDiary.sql`; `src/Booker.Application/Diary/**` (feed, shading, moves); `AppointmentBookingService.RescheduleAsync` (optional new staff/resources, ADR-047); `DiaryRepository.cs`, `KbProcedures`; `DiaryController.cs`, `DiaryViewModels.cs`, `Views/Diary/Index.cshtml`, sidebar link; `wwwroot/js/modules/diary/{layout,diary,editor}.js`, `diary-page.js`, `http.js` JSON helpers; diary styles and tokens; 101 English and French strings (diary, statuses, every `Booking.*` reason); tests (unit, JS, integration, end-to-end, architecture), test template `tests/Shared/Templates/test.rehearsal-rooms.v1.json`; docs: DECISIONS (ADR-047 to 050), DATABASE, ENGINE_FREEZE_REVIEW change log, PROGRESS, TEST_RESULTS |
| **TESTS EXECUTED** | 396: unit 231 (including 15 Node tests run as one), architecture 42, integration 108, end-to-end 15. All passed |
| **BUILD RESULT** | Succeeded, 0 warnings |
| **ARCHITECTURAL COMPLIANCE** | Pass: no inline SQL; one diary module driven by configuration (new architecture test); engine change recorded |
| **STORED PROCEDURE COMPLIANCE** | Pass: tenant-scoped, catalogued, no dynamic SQL |
| **TENANT ISOLATION** | Pass: another business's appointments cannot be read, moved or listed (integration test) |
| **THEME / LOCALISATION COMPLIANCE** | Pass: end-to-end flows in light/English and dark/French; colours only from tokens; axe finds no serious issues in either theme |
| **INDUSTRY INDEPENDENCE** | Pass: salon (stylist columns) and rehearsal rooms (room columns) use the same page, script and endpoints |
| **KNOWN ISSUES** | See below |
| **NEXT PHASE** | Phase 6: Advanced booking, after review |

### Phase 5 notes and known limitations

* The editor edits an appointment's first service, first staff member and first resource. Appointments with
  several services keep the others unchanged; adding services in the editor comes with Phase 6 (multiple
  services, group sessions, attendees list, recurrence).
* Appointment fields marked "show in diary" and the template's `display` settings (label and tooltip fields,
  colour by resource) are not used on the diary blocks yet; blocks show customer, service and status.
* The week view shows the location's opening hours as shading unless one staff member or resource is
  filtered.
* There is no quick "new customer" in the editor; customers are added on the customers screen.
* Moving between locations from the diary is not offered; the editor's location field does it.
* On a phone, the business switcher and the language selector in the top bar overlap at 375px wide (layout from
  Phase 1, not the diary).
* The test template for rehearsal rooms uses a test-only industry; the real studio industries arrive in
  Phase 7.

## Phase 4 completion report (spec §45)

| | |
|---|---|
| **PHASE** | 4: Generic booking engine |
| **STATUS** | Complete, pending review |
| **IMPLEMENTED** | Requirement model with offsets (staff, resources, attendees); allocations with preparation, clean-up and travel; availability context in one round trip and free-time search; rules (notice, advance, durations, variable durations, capacity, places, recipients, appointment fields including `countsAsAttendees`, sub-statuses); allocation of named or "any" staff and resources (qualification, locations, hours, breaks, time off, closures, pooled units, room size); pricing (Fixed, PerHour with per-resource and per-staff rates, deposits); create, update, move, resize, cancel, status changes with transitions and history; temporary reservations with expiry, confirmation and release; places on group sessions; `IBookingCommandGuard` extension point inside the transaction; outbox events; authoritative conflict check in SQL; time-zone and clock-change handling |
| **DATABASE OBJECTS CREATED** | Migration `0005_Booking_Engine.sql`: 9 tables (`KB_ServiceResources`, `KB_AppointmentStatuses`, `KB_AppointmentStatusTransitions`, `KB_Appointments`, `KB_AppointmentServices`, `KB_AppointmentStaff`, `KB_AppointmentResources`, `KB_AppointmentAttendees`, `KB_AppointmentStatusHistory`, `KB_OutboxEvents`), new columns on `KB_ServiceRequirements` and `KB_StaffServices`, 4 new table types (and the requirement type recreated); seed `006_AppointmentStatuses.sql`; 13 new procedures (121 in total) and 6 changed |
| **FILES CREATED OR MODIFIED** | `database/migrations/0005_*`, `database/seed/006_*`, `database/stored-procedures/**`; `src/Booker.Domain/Booking/**` and booking exceptions; `src/Booker.Application/Booking/**`; `AppointmentRepository.cs` (appointments, availability, statuses), `KbProcedures`, `ParameterBuilder`, `SqlErrorTranslator` (51001–51004); service repository and service screen (keeps requirement offsets); tests in unit, integration and architecture projects; docs: ENGINE_FREEZE_REVIEW (new), DECISIONS (ADR-040 to 046), DATABASE, PROGRESS, TEST_RESULTS |
| **TESTS EXECUTED** | 384: unit 230, architecture 41, integration 103, end-to-end 10. All passed |
| **BUILD RESULT** | Succeeded, 0 warnings |
| **ARCHITECTURAL COMPLIANCE** | Pass: no inline SQL; every procedure catalogued; engine folders free of entitlements, plans, industries and templates (new architecture test) |
| **STORED PROCEDURE COMPLIANCE** | Pass: naming, no dynamic SQL, every write re-checks tenancy and conflicts inside its own transaction |
| **TENANT ISOLATION** | Pass: another business's services, staff, customers and appointments are refused by the engine and by the procedures (integration test) |
| **CONCURRENCY** | Pass: 20 simultaneous bookings of one stylist give exactly one appointment; 20 identical plans to the procedure give one (three for a pool of three); 10 requests for 3 class places give three |
| **THEME / LOCALISATION COMPLIANCE** | No screens in this phase. Reason codes (`Booking.*`) get their English and French messages with the diary (Phase 5) |
| **INDUSTRY INDEPENDENCE** | Pass: the 12 categories and rehearsal rooms all book through the same planner (ENGINE_FREEZE_REVIEW.md) |
| **KNOWN ISSUES** | See below |
| **NEXT PHASE** | Phase 5: Universal diary interface, after review |

### Phase 4 notes and known limitations

* There are no booking screens yet; the diary (Phase 5) is the first user of the engine. The engine's reason
  codes (`Booking.*`) need English and French messages then.
* There is no screen yet for requirement offsets, per-resource prices or per-staff prices; they can be set through
  the repositories (and are kept when a service is saved).
* Staff working hours are read in the appointment's location time zone. Staff who work at locations in
  different time zones are not supported yet.
* Travel time is a fixed number of minutes per business (open question Q5); service areas are Phase 6.
* Group-session prices are stored per appointment; per-place pricing and payment come with Phases 6 and 10.
* Recurrence, waiting lists, attendance, packages and linked appointments are Phase 6, on top of the frozen engine.
* `KB_SP_Appointment_ReleaseExpiredHolds` exists but nothing runs it on a schedule yet (the background job host
  arrives with notifications). Expired holds already stop blocking time without it.
* The diary list procedures (`KB_SP_Appointment_ListForDiary`) come with the diary in Phase 5 (done).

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
* Phase 3 core business management.
* Phase 4 generic booking engine.
* Phase 5 universal diary.
* Phases 6–12 (merged).
* Phase 13 dashboards and administration (in review).
* Phase 14 new industry acceptance test (this report).

## Outstanding requirements

* Phase 15 (see DEVELOPMENT_PLAN.md).
* Phase 1 follow-ups listed under known issues.
* Commit DEPLOYMENT.md in Phase 15.

## Open questions for Tim

| # | Question | Proposed default | Needed by |
|---|---|---|---|
| Q1 | Hosting target | Host-agnostic design; Azure UK South suggested | Phase 15 |
| Q3 | Stripe Connect account configuration | Direct charges, business as merchant (ADR-017) | Phase 10 |
| Q4 | SMS sender identity | Optional alphanumeric sender id per business, else the Twilio number (built) | Phase 12 |
| Q5 | Travel time source | Configured minutes, per service area since Phase 6; mapping API later | Later |
| P1 | EUR prices for plans and SMS packages | Tim sets them in Stripe | Phase 10 |

## Next action

Tim reviews the Phase 13 and Phase 14 pull requests. After approval, Phase 15 (security and production readiness) starts.
