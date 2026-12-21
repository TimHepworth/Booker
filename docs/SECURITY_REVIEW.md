# Security and production readiness review (Phase 15)

_21 Dec 2026. Scope: the whole application, database and deployment configuration at the end of Phase 14, plus
the Phase 15 changes. Each finding says what was checked, what was found and what was done. Where a check is
automated, the test is named; it runs with every build._

## Summary

| # | Finding | Severity | Status |
|---|---|---|---|
| 1 | A SQL Server `sa` connection string with its password is committed in `src/Booker.Web/appsettings.json` | **Critical** | **Open: needs Tim** (see below) |
| 2 | No real email sender: production could not send confirmation or reset emails | High | Fixed: SMTP sender (ADR-099) |
| 3 | Nothing stopped a production start with missing secrets or an http base address | High | Fixed: start-up readiness check (ADR-100) |
| 4 | The application did not start when the database was down at start-up (Stripe price sync threw) | Medium | Fixed: logged, start continues; readiness probe reports the database |
| 5 | Key ring kept only in the machine's user profile; lost on a new container or second instance | Medium | Fixed: `DataProtection:KeyDirectory`, warning when unset (ADR-101) |
| 6 | No reconciliation between Stripe payments, SMS purchases and the wallet ledger | Medium | Fixed: reconciliation procedure, job and admin page (ADR-102) |
| 7 | Status pages (400, 404) rendered with a CSP nonce that did not match the header, so their theme script was blocked | Low | Fixed in `SecurityHeadersMiddleware` |
| 8 | Outline buttons fell just short of 4.5:1 contrast on some business pages; a table and the home page scrolled sideways on phones | Low (accessibility) | Fixed |
| 9 | Behind a proxy the app could not tell a request was https | Medium | Fixed: forwarded headers, configurable known proxies |
| 10 | Tenant isolation relies on parameters and composite keys, not SQL Server Row-Level Security | Accepted | ADR-007 (RLS deferred); covered by the sweep below |

### Finding 1: committed `sa` credential (critical, open)

`src/Booker.Web/appsettings.json` contains `ConnectionStrings:Booker` for server `BTHOT01`, database `QuizTrek`,
login `sa`, **with its password**, added in commit `1ba29c7`. It is in the repository history, so removing the line
does not remove the secret. It was not changed here because it is Tim's own commit and may be in use.

Recommended, in order:

1. **Rotate the `sa` password on BTHOT01 now**, and any other server where the same password is used.
2. Replace the value in `appsettings.json` with an empty string, and set `ConnectionStrings__Booker` as an
   environment variable or user secret on each machine (DEPLOYMENT §4.1).
3. Use a login that is only in `kb_app_executor` for the application (`tools/create-app-login.sql`), never `sa`.
   The start-up check now warns when the login is `sa`.
4. Optionally rewrite the history to drop the value; rotation (step 1) is what actually makes it safe.

## What was checked

### Authentication and sessions

* ASP.NET Core Identity: 10-character passwords with upper, lower and digit; lockout after 5 failures for
  15 minutes; confirmed email required to sign in; anti-enumeration on register and reset.
* Cookie `.KeyBooker.Auth`: HttpOnly, Secure outside Development, SameSite=Lax, 14 days sliding.
* Rate limits on sign-in and registration, and on public booking reads and writes.
* Key ring encrypted at rest with a certificate, now kept in a shared folder (finding 5).

### Authorisation (automated: `SecurityReviewTests`)

* Every action allows anonymous access only in the reviewed controllers: Account, Home, I18n, Preferences,
  PublicBooking (rate limited), DevMailbox (404 outside Development), StripeWebhooks and SmsCallbacks (both
  signature-checked). A new anonymous action anywhere else fails the build.
* Every `/app` route requires a signed-in user; every `/admin` route requires the PlatformAdministrator role.
* Antiforgery is skipped only on the two webhook controllers.
* `Html.Raw` appears only in the development mailbox and the diary's encoded JSON island; no relaxed JSON escaping.
* Every redirect target is a literal, a local path, or one of a reviewed set of values built from validated input
  (no open redirects).

### Tenant isolation (automated: `TenantIsolationSweepTests`, plus the per-feature tests of earlier phases)

Business A's records are given a unique marker. Signed in to business B, every business page with an id in its
route (read from the endpoint table, so new pages are covered without a test change) is requested, and every
business form with an id is posted, with every one of A's ids. B never sees A's marker and nothing of A's
changes (fingerprint of A's rows before and after).

### Database permissions (automated: `DatabaseSecurityTests`)

* The application login has only CONNECT and membership of `kb_app_executor`; it is not sysadmin or db_owner.
* `kb_app_executor` holds only `EXECUTE` on `KB_SP_` procedures (275 grants) and on `KB_TT_` table types: no table,
  view or function permission.
* No procedure uses dynamic SQL or `EXECUTE AS`.
* No inline SQL in runtime C# (architecture tests from Phase 1).

### Web hardening

Content Security Policy with a per-request nonce (no inline script otherwise, `frame-ancestors 'none'`,
`form-action` limited to the site and Stripe), `X-Content-Type-Options`, `Referrer-Policy`, `X-Frame-Options: DENY`,
`Cross-Origin-Opener-Policy: same-origin` (new), `Permissions-Policy`, HSTS and https redirect outside Development,
`AllowedHosts` set for production. Checked by `ProductionReadinessTests`.

### Secrets and logging

* Stripe, Twilio, SMTP and certificate secrets are read from configuration only; none are committed except
  finding 1. `appsettings.Production.json` holds no secrets.
* Logs never contain passwords, tokens, card data, message text or email addresses; the SMTP sender logs the
  message category only. Readiness messages name a setting, never its value (tested).

### Payments and SMS credits

* Stripe webhooks are signature-checked, stored once by event id and processed idempotently (Phase 10).
* New reconciliation (finding 6) checks: paid checkouts without a payment; refund totals; payment status against
  Stripe status; SMS purchases credited exactly once and only when paid; refunds reflected in the wallet; checkouts
  and purchases stuck pending; invoices paid short; dead webhooks. `PaymentReconciliationTests` creates each case;
  the Stripe refund and SMS purchase tests now finish by asserting a clean reconciliation.
* Live Stripe and Twilio test-mode runs have not been done here (no credentials in this environment).

### Performance and concurrency (automated: `PerformanceTests`, `ConcurrentBookingLoadTests`)

* A business with two years of diary (35,040 appointments, 20,000 customers) next to a neighbour with 11,680: every
  page and engine call measured stayed under 200 ms median (results in TEST_RESULTS). Customer "contains" search is
  the slowest at about 150 ms; it scans the business's own customers and is fine to well beyond 100,000 customers.
* 160 bookings released at once on the same staff and hours: exactly one booking wins each stylist and hour, and the
  database never holds two overlapping active allocations for anyone. The first run found a deadlock, which turned
  out to be between the test's own bulk seed and a booking (fixed in the test by taking table locks in the
  booking's order); two bookings never deadlocked each other.
* Observation: when many customers ask for "anyone" at the same time, a request whose chosen stylist is taken a
  moment earlier is refused rather than trying the next free stylist; the customer picks again. The engine is
  frozen (ENGINE_FREEZE_REVIEW), so this is recorded rather than changed.

### Accessibility, themes, languages, phones (automated: `Phase15SiteSweepTests`)

Every page a browser can open (public pages signed out; every business and admin page signed in, with real ids)
in four combinations covering light, dark and system themes, English and French, and four kinds of business:
axe (WCAG 2.2 AA) has no serious or critical findings, the chosen theme and language are applied, no resource key
shows instead of text, and nothing scrolls sideways at 390 px. `LocalizationResourceTests` also checks that French
text equals English only for a reviewed list of words that are the same in both languages.
