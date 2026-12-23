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


## Phase 5: Universal diary interface

| | |
|---|---|
| Execution date | 21 Dec 2026 |
| Environment | Cloud workspace, Ubuntu 24.04; .NET SDK 10.0.116; SQL Server 2022 in Docker; Chromium (Playwright build 1243, pre-installed); Node.js 22 |
| Build command | `dotnet build Booker.sln` |
| Build result | Succeeded, 0 warnings, 0 errors |
| Test command | `dotnet test --solution Booker.sln --no-build`, with `BOOKER_TEST_SQL_ADMIN` and `BOOKER_E2E_CHROMIUM` set |
| Result | **396 passed, 0 failed, 0 skipped** |

| Project | Tests | Result |
|---|---|---|
| Booker.UnitTests | 231 | Passed |
| Booker.ArchitectureTests | 42 | Passed |
| Booker.IntegrationTests | 108 | Passed |
| Booker.EndToEndTests | 15 | Passed |

New in Phase 5:

* `DiaryTests` (5 integration, through HTTP): the salon template and a rehearsal-rooms template get different
  diary configurations (staff columns vs room columns, slot size, hours, terms, buffers, variable lengths, the
  band-name field) from the same page and script; the feed returns only the visible range, in local time, with
  buffers and shading for staff hours and location hours; moves onto a booked time or outside working hours are
  refused with a localised reason and change nothing; a stale row version is refused; resizes; a drag to
  another staff column reassigns the appointment; the editor creates, updates (with a status change) and cancels;
  another business's appointment cannot be read, moved or seen in the feed.
* `Phase5DiaryTests` (5 end-to-end, Chromium): create (click an empty slot), move (drag), resize (drag the
  bottom edge), drag to another column and cancel, in light/English and dark/French; a drag onto a booked time
  is refused, the appointment goes back to where it was, and the reason shows in the page language; keyboard
  moves and resizes (Alt + arrows), week and month views and navigation; on a phone the diary opens as a list
  with large touch targets and the editor replaces dragging; the rehearsal-rooms template draws room columns
  with buffers and its own words. Axe (WCAG 2.2 AA) finds no serious or critical issues on the day, week and
  month views in both themes.
* `JavaScriptModuleTests` (1 unit) runs `node --test tests/js/*.test.mjs`: 15 tests of the diary layout maths
  (dates without time-zone drift, weeks by culture, month grids, visible ranges, snapping, midnight splitting,
  side-by-side lanes, drops, resizes, shading).
* Architecture: the diary code (JavaScript, view, controller, service) may not name industries, templates or
  categories, and there is only one diary module.

Failures during development, fixed before the run above: Bootstrap tooltips sat over the resize handle (now
`pointer-events: none`); axe measured toolbar buttons mid-transition and Bootstrap's grey outline buttons were
too faint (toolbar buttons now use the design tokens, without transitions); the "not available" message
blamed working hours when the staff member was simply booked (reworded); test set-up mistakes (a template's
resource type created twice, a required "number of musicians" field not supplied, a check made before the
move request had finished).

`KB_SP_Appointment_ListForDiary` was also applied to the Phase 4 database at compatibility level 130.

## Phase 6: Advanced booking

| | |
|---|---|
| Execution date | 21 Dec 2026, 11:53 UTC |
| Environment | Cloud workspace, Ubuntu 24.04; .NET SDK 10.0.116; SQL Server 2022 in Docker; Chromium (Playwright build 1243, pre-installed); Node.js 22 |
| Build command | `dotnet build Booker.sln` |
| Build result | Succeeded, 0 warnings, 0 errors |
| Test command | `dotnet test --solution Booker.sln --no-build`, with `BOOKER_TEST_SQL_ADMIN` and `BOOKER_E2E_CHROMIUM` set; `node --test "tests/js/*.test.mjs"` (15 passed) |
| Result | **431 passed, 0 failed, 0 skipped** |

| Project | Tests | Result |
|---|---|---|
| Booker.UnitTests | 250 | Passed |
| Booker.ArchitectureTests | 42 | Passed |
| Booker.IntegrationTests | 122 | Passed |
| Booker.EndToEndTests | 17 | Passed |

New in Phase 6:

* `AdvancedBookingUnitTests` (19 unit): weekly series stay at 18:00 local across both clock changes in London
  and Paris (UTC hour checked on each side); a daily series at a time skipped by the clock change; weekday
  masks, fortnightly, monthly on the 31st, end dates and counts; invalid patterns give reason codes; services
  back to back and side by side; a party too big for any free table gets a configured combination only when
  combinations are on.
* `AdvancedBookingTests` (12 integration, real procedures): a weekly series across the October clock change in
  London (with a conflicting date reported, then booked at another time) and in Paris; recurrence refused when
  off and for a frequency the business doesn't allow; the horizon job (`BookingMaintenanceService`) creating the
  lessons that come within the horizon, once, and doing nothing when recurrence is off; "this and following"
  split (new rule with its parent, later occurrences cancelled, new ones on the new day and time) and "cancel
  this and following"; **capacity concurrency** (12 people racing for 8 places: exactly 8 booked); attendance on
  and off; **waiting-list offer on cancellation** (offered in joining order when a place is freed, accepted into
  the session, waiting list closed when the session is cancelled; a cancelled one-to-one time offered to someone
  waiting for that service and window); expired offers refused and passed on; waiting lists off; **package
  balance under concurrency** (10 simultaneous redemptions of a 5-session package: exactly 5 succeed, balance
  0; cancelling returns one); someone else's package and packages off refused; follow-ups booked and linked in
  one step, unknown kinds and links off refused; service areas (longest prefix, area staff only, area travel
  time, outside area and staff outside area refused, off books anyone); a band too big for any room gets two
  rooms together with combinations on and is refused with them off.
* `AdvancedBookingWebTests` (2 integration, HTTP): a private tutor (template with recurrence, packages and
  terms) gets the repeat options, the packages and terms screens and links but not service areas or
  combinations (404); creates a term and a package, sells it on the customer page, books a weekly series inside
  the term (stopped at three by the term), paid with the package, sees it in the editor's extras, and cancels
  this and following (all cancelled, the session returned); a business without the capabilities gets none of
  the screens (404, no links, no repeat fieldset) and a repeat request is refused with `Recurrence.Disabled`.
* `Phase6AdvancedBookingTests` (2 end-to-end, light and dark): the editor's repeat section (Wednesday ticked for
  a Wednesday), booking a series, the repeat icon on the block, the series summary and "this and following"
  in the editor, cancelling the rest of the series; axe finds no serious or critical issues with the editor
  open.

Failures during development, fixed before the run above: a route parameter named `action` (reserved in MVC)
broke every page; occurrences created by the horizon job had no member and were refused by
`KB_SP_Appointment_Create` (now the `Recurrence` source, ADR-053); axe found the empty diary's scroll area not
keyboard-focusable (now focusable, with `role="rowgroup"`), and the editor's grey and red outline buttons and
the weekday buttons below 4.5:1 contrast (now the emphasis text tones); test mistakes (expected dates, staff
hours, the template's reason code `Booking.StaffUnavailable` for a named staff member).

## Phase 7: Industry catalogue

| | |
|---|---|
| Execution date | 21 Dec 2026, 12:31 UTC |
| Environment | Cloud workspace, Ubuntu 24.04; .NET SDK 10.0.116; SQL Server 2022 in Docker; Chromium (Playwright build 1243, pre-installed); Node.js 22 |
| Build command | `dotnet build Booker.sln` |
| Build result | Succeeded, 0 warnings, 0 errors |
| Test command | `dotnet test --solution Booker.sln --no-build`, with `BOOKER_TEST_SQL_ADMIN` and `BOOKER_E2E_CHROMIUM` set; `node --test "tests/js/*.test.mjs"` (15 passed) |
| Result | **459 passed, 0 failed, 0 skipped** |

| Project | Tests | Result |
|---|---|---|
| Booker.UnitTests | 263 | Passed |
| Booker.ArchitectureTests | 42 | Passed |
| Booker.IntegrationTests | 135 | Passed |
| Booker.EndToEndTests | 19 | Passed |

New in Phase 7:

* `SeedTemplateTests` (16 unit, was 3): each of the 12 templates validates against the categories and
  industries read from the seed scripts; one template per category; every seeded industry is listed by exactly
  one template, of its own category; every category has at least four industries, each named in English and
  French; each template enables its category's key capabilities (TEMPLATE_SCHEMA §7).
* `IndustryCatalogueTests` (13 integration): all 64 industries are available on the published version of their
  category's template; for one industry of each template (hairdressers, physiotherapists, counsellors, personal
  trainers, yoga studios, driving instructors, accountants, plumbers, car garages, estate agents,
  photographers, bridal boutiques) the business applies the industry, is set up from the template's defaults
  as onboarding does (resources, services with their requirements, a service area where used, a recipient where
  used), runs with every capability its template enables, and books every default service through the one
  engine: initial status, length, staff and resources, group capacity and recipient as configured.
* `Phase7IndustriesTests` (2 end-to-end): `/industries` reached from the home page, in English and light theme
  and in French and dark theme: 12 categories, all industries, capability and terminology lines; on a desktop
  and a 390-pixel phone (no sideways scrolling); no serious axe findings.
* `PresentationRulesTests.Core_layers_contain_no_industry_specific_logic` now also looks for the new
  industries' words (chiropractor, counsellor, yoga, solicitor, plumber, surveyor, tailor and others).

The first end-to-end run found the category jump links below 4.5:1 contrast in both themes (Bootstrap's
secondary outline colour); they now use the secondary emphasis colour, as the diary editor does. Re-run: passed.

## Phase 8: Public online booking

| | |
|---|---|
| Execution date | 21 Dec 2026 |
| Environment | Cloud workspace, Ubuntu 24.04; .NET SDK 10.0.116; SQL Server 2022 in Docker; Chromium (Playwright build 1243, pre-installed); Node.js 22 |
| Build command | `dotnet build Booker.sln` |
| Build result | Succeeded, 0 warnings, 0 errors |
| Test command | `dotnet test --solution Booker.sln --no-build`, with `BOOKER_TEST_SQL_ADMIN` and `BOOKER_E2E_CHROMIUM` set; `node --test "tests/js/*.test.mjs"` (15 passed) |
| Result | **487 passed, 0 failed, 0 skipped** |

| Project | Tests | Result |
|---|---|---|
| Booker.UnitTests | 264 | Passed |
| Booker.ArchitectureTests | 42 | Passed |
| Booker.IntegrationTests | 160 | Passed |
| Booker.EndToEndTests | 21 | Passed |

New in Phase 8:

* `PublicBookingTests` (20 integration): for one industry of each of the 12 templates, a business set up from
  its template is found by its slug, times are found with no customer, and a customer books online through
  `PublicBookingService` (public source, no creating user, public initial status, price from the engine,
  manage view). A salon customer books the stylist they choose, the time is then taken for that stylist and a
  repeat booking is refused (`PublicBooking.TimeTaken`); the same email is the same customer and is not
  changed. Unknown services and staff, too many places, a time inside the notice or off the grid, and services
  not bookable online are refused. A studio's price per hour is recalculated for the hours chosen and the room
  then blocks others. A yoga customer joins a scheduled class with three places, too many places are refused,
  and cancelling gives them back. A plumber needs an address inside the service area; field answers are stored.
  A deposit is refused (`PublicBooking.PaymentUnavailable`) and a free service still books. Cancelling works
  before the notice and is refused inside it. One business cannot reach another's services or bookings.
* `PublicBookingWebTests` (5 integration over HTTP): the whole flow in French (steps, review, agreement
  required, confirmation, manage page, cancellation); a time taken since the review returns 409 with the times
  shown again, and a forged start time is not booked; the honeypot, a forged form ticket and a form sent too
  quickly are refused; the page returns 429 after the read limit; unknown businesses, forged tokens and another
  business's token are 404.
* `Phase8PublicBookingTests` (2 end-to-end): a salon in English and light theme, a photographer's studio in
  French and dark theme, clicked through every step to confirmation, the manage link and cancellation, on a
  desktop and a 390-pixel phone, with no serious axe findings on any step.
* `BookingEngineUnitTests.A_probe_for_times_needs_no_customer_but_keeps_every_other_capacity_rule` (1 unit).

The first runs found: two forms using a manual antiforgery token instead of the tag helper, and a hard-coded
honeypot label (architecture tests); the manage page's `booked=1` flag not read as true and the anti-spam
message not shown after the redirect (web tests); outline buttons and links below 4.5:1 contrast in both themes
(axe). All fixed; re-run: passed.

## Phase 9: Subscription entitlements

| | |
|---|---|
| Execution date | 21 Dec 2026 |
| Environment | Cloud workspace, Ubuntu 24.04; .NET SDK 10.0.116; SQL Server 2022 in Docker; Chromium (Playwright build 1243, pre-installed); Node.js 22 |
| Build command | `dotnet build Booker.sln` |
| Build result | Succeeded, 0 warnings, 0 errors |
| Test command | `dotnet test --solution Booker.sln --no-build`, with `BOOKER_TEST_SQL_ADMIN` and `BOOKER_E2E_CHROMIUM` set; `node --test "tests/js/*.test.mjs"` (15 passed) |
| Result | **521 passed, 0 failed, 0 skipped** |

| Project | Tests | Result |
|---|---|---|
| Booker.UnitTests | 282 | Passed |
| Booker.ArchitectureTests | 43 | Passed |
| Booker.IntegrationTests | 173 | Passed |
| Booker.EndToEndTests | 23 | Passed |

New in Phase 9:

* `SubscriptionEntitlementTests` (10 integration): a new business starts on Free; capability filtering for a
  yoga studio and a photographer's studio on Free and Standard (recurrence, groups and resource scheduling switched
  off and on, the resource-as-column exception); overrides on, expired and deleted, and invalid overrides refused;
  **60 simultaneous bookings against a limit of 50: exactly 50 succeed, 10 are refused with
  `Subscription.LimitReached.MonthlyAppointments`, and the counter reads 50**; reschedules, cancellations and
  released reservations do not count, a confirmed reservation does, a full month refuses new bookings and
  confirmations; a group session counts once; staff, location and resource limits, including five staff added at
  once against a limit of one (exactly one succeeds); **a downgrade from Professional to Free keeps every staff
  member, resource, location and appointment, and only makes the extra staff and resources not bookable**; a
  lapsed grace period and a cancellation fall back to Free; an unknown plan is refused; a business without
  online booking has no public page.
* `SubscriptionWebTests` (3 integration over HTTP): the pricing page lists three plans with Standard recommended,
  monthly and annual prices and savings; a Free business sees "0 of 50" appointments and "1 of 1" staff on the
  plan page and dashboard, the staff limit hint, the staff form refused with the plan message, diary views Day and
  Week only and a 35-day feed refused (403); a Professional business has all four views, no limits, and the staff
  form saves.
* `EntitlementUnitTests` (18 unit): the capability filter rule and its resource exception, unknown features and
  limits, which booking operations count, and the month start in London, Paris and New York.
* `Application_code_never_names_a_subscription_plan` (1 architecture), and the engine check now also forbids
  `Subscription` and `"Free"`.
* `Phase9PlansTests` (2 end-to-end): pricing (monthly and annual) and the plan page in English/light and
  French/dark, on a desktop and a 390-pixel phone, with the limit hint, and no serious axe findings.

The first runs found: the race test's times outside the location's opening hours and a group session booked
outside its coach's hours (test set-up); the diary feed tests without a start date (test); **an existing Phase 3
bug: the new-staff form could never be saved, because the empty time-off form on the page was validated with it
("Enter From")**, fixed with `[ValidateNever]`; a comparison table that scrolls on a phone without keyboard
access, a "Compare plans" button, alert links and body links in the light theme below 4.5:1 contrast (axe). All
fixed; re-run: passed.

## Phase 10: Stripe commerce

| | |
|---|---|
| Execution date | 21 Dec 2026, 14:12 UTC |
| Environment | Cloud workspace, Ubuntu 24.04; .NET SDK 10.0.116; SQL Server 2022 in Docker; Chromium (Playwright build 1243, pre-installed); Node.js 22; Stripe.net 53.3.0 |
| Build command | `dotnet build Booker.sln` |
| Build result | Succeeded, 0 warnings, 0 errors |
| Test command | `dotnet test --project tests/<project> --no-build` for each project, with `BOOKER_TEST_SQL_ADMIN` and `BOOKER_E2E_CHROMIUM` set; `node --test "tests/js/*.test.mjs"` (17 passed) |
| Result | **554 passed, 0 failed, 0 skipped** |
| Stripe test mode (live API) | **Not run.** This workspace has no Stripe test keys and its network does not allow `api.stripe.com`. The Stripe API is replaced by `FakeStripe` in the automated tests; the live steps are in [STRIPE_TESTING.md](STRIPE_TESTING.md) |

| Project | Tests | Result |
|---|---|---|
| Booker.UnitTests | 297 | Passed |
| Booker.ArchitectureTests | 45 | Passed |
| Booker.IntegrationTests | 187 | Passed |
| Booker.EndToEndTests | 25 | Passed |

New in Phase 10:

* `StripeBillingTests` (6 integration, through the real webhook endpoints and worker step): **signature checks**
  (tampered body, wrong endpoint's secret, unknown secret, a signature ten minutes old, no header, a Connect event
  without an account: all 400 and nothing stored; a retried delivery stored once); **Checkout over HTTP** (the
  redirect back alone changes nothing and the page waits; the plan changes only after `checkout.session.completed`;
  the same event again plus Stripe's own subscription events leave one subscription row and one `StripeSync`
  event; with a live subscription, buying again and "Manage" go to the Customer Portal; paid invoices listed with
  Stripe's links, drafts hidden); **out-of-order events** (past_due starts a 14-day grace period; an older
  past_due event delivered after recovery leaves it active; a replacement subscription survives the old one's
  deletion arriving afterwards; cancelling falls back to Free); **downgrade remediation** (Professional to
  Standard keeps all six staff and leaves five bookable; after a lapsed grace period and Stripe's cancellation,
  one); a failing event retried with backoff and set aside as `Dead` after the last attempt while others carry on;
  permission and refusal paths.
* `StripePaymentTests` (8 integration over HTTP): **Connect onboarding** (account created once, return re-fetches
  it, payments only once `card_payments` is active, `account.updated` by webhook, an unknown account ignored); **a
  20% deposit** set on the payments page, refused with a message while the business cannot take payments, then
  charged on the connected account (10.00 of 50.00, no platform fee), held as `Reserved`, the return page waiting,
  **confirmed only by the webhook**, duplicate and second completion events recording one payment; **full
  prepayment**; **release** on the customer's cancel return, on Stripe's expiry webhook and when the hold ends
  before Stripe's 30 minutes (the worker expires the session); **a late payment refunded in full** and the page
  saying so, once only; **refunds** partial then full, more than is left refused, webhooks for them changing
  nothing, dashboard refunds pending then succeeded, a foreign account's refund ignored, a refused refund marked
  Failed with a message; another business cannot see or refund a payment (404).
* `StripeUnitTests` (15 unit): the verifier (identity read, platform vs Connect secrets, tampered, stale, unsigned,
  malformed, no secret configured), minor-unit conversion including zero-decimal currencies, refund status
  mapping, the capability check.
* `poll.test.mjs` (2 JS): the waiting page reloads when the state changes and gives up with a note.
* Architecture: Domain and Application never reference Stripe.net; the engine files never mention payments or
  Stripe.
* `Phase10StripeTests` (2 end-to-end, English/light and French/dark): billing with Checkout, the waiting page
  moving on by itself after the webhook, invoices; payments with Connect and a deposit setting; a customer on a
  phone booking, being sent to Stripe (a routed placeholder page) and coming back to a waiting page that moves to
  the booking once the webhook confirms it; the payment's page; no serious axe findings and no sideways scrolling.

The first runs found: the review page still refused every booking with a deposit (Phase 8 rule) and did not keep
"can pay" when re-rendered (fixed in the controller); the "Plan and usage" header button below 4.5:1 contrast in
the light theme (the emphasis colour now applies to all page-header outline buttons); the return URL in the
browser test pointing at the configured public base URL (the test now follows the path). All fixed; re-run:
passed.

## Phase 11: SMS credit wallet

| | |
|---|---|
| Execution date | 21 Dec 2026 |
| Environment | Cloud workspace, Ubuntu 24.04; .NET SDK 10.0.116; SQL Server 2022 in Docker; Chromium (Playwright, pre-installed); Node.js 22; Stripe.net 53.3.0 |
| Build command | `dotnet build Booker.sln --no-incremental` |
| Build result | Succeeded, 0 warnings, 0 errors (two xUnit2029 analyser warnings in a Phase 10 test fixed) |
| Test command | `dotnet test --project tests/<project> --no-build` for each project, with `BOOKER_TEST_SQL_ADMIN` and `BOOKER_E2E_CHROMIUM` set; `node --test "tests/js/*.test.mjs"` (17 passed) |
| Result | **577 passed, 0 failed, 0 skipped** |
| Stripe test mode (live API) | **Not run** (no test key in this workspace yet). Steps in [STRIPE_TESTING.md](STRIPE_TESTING.md) §6 |

| Project | Tests | Result |
|---|---|---|
| Booker.UnitTests | 301 | Passed |
| Booker.ArchitectureTests | 45 | Passed |
| Booker.IntegrationTests | 204 | Passed |
| Booker.EndToEndTests | 27 | Passed |

New in Phase 11:

* `SmsWalletTests` (10 integration, SQL Server): a new business has an empty wallet that reconciles;
  **50 concurrent 3-credit reservations against 100 credits: exactly 33 succeed**, 1 available and 99 reserved, 33
  ledger entries; **20 concurrent reservations of the same message hold it once**, a different amount for it is
  53002; **10 concurrent consumes racing 10 releases of one reservation settle it once**; release, consume after
  release refused, usage settled lower (difference returned), higher (extra taken) and beyond the balance (zero
  floor, `ProviderVarianceAbsorbed`), settling again idempotent or 53002; adjustments idempotent, audited, reason
  required, never below zero; the ledger refuses UPDATE and DELETE (50410) and reconciliation catches a wallet
  changed outside the procedures; another business cannot consume or release a reservation and the same reference
  is separate per business; expired reservations released once; input checks. Every test ends with
  `Reconcile` returning no rows.
* `SmsCreditPurchaseTests` (7 integration, over HTTP and the real webhook endpoint): the page lists the packages
  with savings and the recommended one, and does not sell a package without a Stripe price; Checkout uses the
  package's price and the business's Stripe customer; **the redirect back alone adds nothing** and the page waits;
  a forged event for an unpaid session adds nothing; the paid session adds 250 credits once despite retries and
  extra events; **the same paid session applied 20 times at once adds credits once**; **an amount or currency that
  does not match adds nothing** (event Failed); expiry and failed asynchronous payments close the purchase, a
  delayed payment counts once; **refunds**: half refunded removes 50 of 100, the rest after 40 were used removes
  10 and records a shortfall of 40, repeats change nothing; a refund on a charge that is not an SMS purchase is
  ignored; another business's purchase is a 404.
* `SmsCreditUnitTests` (4 unit): the spec's packages give 0, 8, 16, 25, 33 and 41% savings; savings never
  negative and unpriced packages dropped; 53001/53002 mapping; per-credit prices to three decimals in English and
  French.
* `Phase11SmsCreditsTests` (2 end-to-end, English/light and French/dark): buy credits, wait, the page polls and
  shows them, history; axe finds nothing serious; no sideways scroll at phone width.

## Phase 12: SMS reminders

| | |
|---|---|
| Execution date | 21 Dec 2026 |
| Environment | Cloud workspace, Ubuntu 24.04; .NET SDK 10.0.116; SQL Server 2022 in Docker; Chromium (Playwright, pre-installed); Node.js 22; Stripe.net 53.3.0 |
| Build command | `dotnet build Booker.sln --no-incremental` |
| Build result | Succeeded, 0 warnings, 0 errors |
| Test command | `dotnet test --project tests/<project> --no-build` for each project, with `BOOKER_TEST_SQL_ADMIN` and `BOOKER_E2E_CHROMIUM` set; `node --test "tests/js/*.test.mjs"` (20 passed) |
| Result | **650 passed, 0 failed, 0 skipped** |
| Twilio and Stripe (live APIs) | **Not run** (no credentials in this workspace; `api.twilio.com` is not allowed by the network). The Twilio adapter is tested against a scripted HTTP handler, the rest with a scripted provider. Steps in [STRIPE_TESTING.md](STRIPE_TESTING.md) §7–§8 |

| Project | Tests | Result |
|---|---|---|
| Booker.UnitTests | 349 | Passed |
| Booker.ArchitectureTests | 45 | Passed |
| Booker.IntegrationTests | 227 | Passed |
| Booker.EndToEndTests | 29 | Passed |

The migrator also ran on a fresh database and again over an existing Phase 12 database (procedures re-applied, no
errors).

New in Phase 12:

* `SmsSegmentCalculatorTests` (16 unit): GSM-7 160/153 and UCS-2 70/67 splits, extension characters counted twice
  and never split, French against the official GSM table (é, è, à in it; ê, ô, ç, À not), emoji pairs.
* `SmsMessagingTests` (32 unit): UK and French numbers to E.164; tokens in the appointment's time zone and
  language; the preview's encoding and credits; sender id rules; every reason a message is stopped just before
  sending; the **Twilio adapter** against a scripted handler (request form with smart encoding off, sender id,
  callback; 21211 and 21610 as refusals; 429, 5xx, 401, network and missing configuration as temporary; status
  and billed segments, `failed` billed 0); callback signature, tampering and account checks; the signature
  matches the vector of Twilio's own validator tests.
* `SmsNotificationTests` (18 integration, SQL Server, scripted provider): **on every plan** a booking sends one
  confirmation and plans the 2-hour reminder only (the 24-hour one would be stale); repeating the pass sends
  nothing twice; the reminder is sent once when due; callbacks settle billed segments (2 billed for an estimate of
  1 takes one more credit, once); French customers get French text; customers who declined SMS or have no number
  get nothing; nothing at all while the business has SMS off; **cancel and move withdraw reminders**, the moved
  appointment gets a new one, cancellation and "moved" messages go out; a cancellation the scheduler has not seen
  yet is caught just before sending; **no credits: nothing sent, one email, balance 0, and nothing sent after a
  later top-up**; a provider outage returns the credits and the retry sends and charges once; an invalid number is
  never charged; `failed` refunded, `undelivered` not, no status moving backwards; a status check settles a
  message with no callback; STOP opts the customer out; unsigned or other-account callbacks refused;
  **low-balance emails once per threshold, re-armed after top-up, no credits used**, thresholds editable;
  **automatic top-up** needs a card and consent, is off by default and can be switched off; charges once while
  processing, credits only on `payment_intent.succeeded` (twice delivered, credited once), stops at the monthly
  limit; a decline or authentication requirement adds nothing, pauses and emails; another business's messages,
  history and rules are out of reach and a pass for one business leaves the other's queue alone. Each ends with the
  wallet reconciling.
* `SmsSettingsWebTests` (5 integration, over HTTP): settings, reminder times, thresholds, wording and reset to the
  default; a refused sender id; the preview JSON (GSM and Unicode, segments, characters that forced Unicode) and
  its antiforgery check; the dashboard warning appears once SMS is on and goes after a top-up; saving a card
  through setup Checkout and switching automatic top-up on only with the authorisation ticked.
* `sms-preview.test.mjs` (3 Node): the preview waits until typing stops, ignores a late answer and shows nothing
  when refused.
* `Phase12SmsMessagesTests` (2 end-to-end, English/light and French/dark): switch reminders on, the live preview
  turns Unicode with an emoji and counts 2 segments for 200 characters, the dashboard warns about the empty
  balance; axe finds nothing serious; no sideways scroll at phone width.

The first runs found: reminder text assertions written against the wrong template; a callback test that sent the
signature header twice; a 404 from the callback endpoint turned into 400 by the status-page re-execution
(antiforgery on the re-executed POST; status pages are now off for that endpoint); remove buttons below 4.5:1
contrast on the list background; and, under full-suite load, the browser test typing before the preview script was
listening (the script now marks the box ready and the test waits for it). Also found in review: a SELECT that
found no row could keep the previous business's values in the automatic top-up loop (variables are now reset for
every business), and payment-intent webhooks for ordinary Checkout purchases could have reached the automatic
top-up procedures (they now only match automatic purchases). All fixed; re-run: passed.

## Phase 13: Dashboards and administration

| | |
|---|---|
| Execution date | 21 Dec 2026 |
| Environment | Cloud workspace, Ubuntu 24.04; .NET SDK 10.0.116; SQL Server 2022 in Docker; Chromium (Playwright, pre-installed); Node.js 22 |
| Build command | `dotnet build Booker.sln` |
| Build result | Succeeded, 0 warnings, 0 errors |
| Test command | `dotnet test --project tests/<project> --no-build` for each project, with `BOOKER_TEST_SQL_ADMIN` and `BOOKER_E2E_CHROMIUM` set; `node --test "tests/js/*.test.mjs"` (20 passed) |
| Result | **683 passed, 0 failed, 0 skipped** |
| Twilio and Stripe (live APIs) | **Not run** (no credentials in this workspace) |

| Project | Tests | Result |
|---|---|---|
| Booker.UnitTests | 349 | Passed |
| Booker.ArchitectureTests | 45 | Passed |
| Booker.IntegrationTests | 236 | Passed |
| Booker.EndToEndTests | 33 | Passed |

The migrator ran on a fresh database (`--create`): migration 0012 and all procedures applied, templates published.

New in Phase 13:

* `DashboardTests` (3 integration): the dashboard figures come from real rows at a fixed clock (today's,
  remaining, completed, upcoming, pending and cancelled counts; working and booked minutes with breaks and time
  off subtracted; per-staff and overall utilisation); another business's appointments never appear; the
  interval arithmetic on its own; the page over HTTP confirms a pending appointment and refuses one belonging to
  another business.
* `AdministrationWebTests` (6 integration, over HTTP): admin pages refused to owners and anonymous visitors;
  business list and review, SMS credit adjustment (idempotent, reason required), entitlement overrides saved and
  removed, audit log; a plan feature changed and restored, taking effect without a restart; new EUR prices (the
  previous one becomes legacy), a duplicate Stripe price refused, configuration sync not overwriting an
  admin-set price; SMS packages created, shown and hidden with audit entries; template upload, publish, retire
  and an invalid upload refused; a dead webhook requeued.
* `Phase13AdministrationTests` (4 end-to-end, English/light and French/dark): the dashboard confirm flow and every
  admin page with axe (nothing serious) and no sideways scroll at phone width.

The first runs found: wrong ledger kind and audit action names in assertions; a hard-coded provider name in a
view (caught by the presentation rules test); axe contrast failures for `code` and outline buttons on table
backgrounds in both themes; and sideways scroll on the plans page at phone width, caused by absolutely positioned
visually hidden table headings escaping the scroll container. All fixed.

## Phase 14: New industry acceptance test

| | |
|---|---|
| Execution date | 21 Dec 2026 |
| Environment | Cloud workspace, Ubuntu 24.04; .NET SDK 10.0.116; SQL Server 2022 in Docker; Chromium (Playwright, pre-installed); Node.js 22 |
| Build command | `dotnet build Booker.sln` |
| Build result | Succeeded, 0 warnings, 0 errors |
| Test command | `dotnet test --project tests/<project> --no-build` for each project, with `BOOKER_TEST_SQL_ADMIN` and `BOOKER_E2E_CHROMIUM` set; `node --test "tests/js/*.test.mjs"` (20 passed) |
| Result | **696 passed, 0 failed, 0 skipped** |

| Project | Tests | Result |
|---|---|---|
| Booker.UnitTests | 350 | Passed |
| Booker.ArchitectureTests | 47 | Passed |
| Booker.IntegrationTests | 244 | Passed |
| Booker.EndToEndTests | 35 | Passed |

The migrator ran over the existing Phase 13 database: the new template was validated and published
(`studio.music-rehearsal.v1.json: published`), the others unchanged. Fresh databases are deployed the same way by
the test fixtures.

New in Phase 14 (details in [NEW_INDUSTRY_ACCEPTANCE.md](NEW_INDUSTRY_ACCEPTANCE.md)):

* `MusicRehearsalRoomsTests` (6 integration, the business's real resolved configuration): the industry is
  selectable and resolves to its template, capabilities, fields and English/French terminology; rooms of 4, 6 and 10
  with rates of 15, 25 and 40 an hour, priced per started hour for the length chosen; too many musicians refused;
  1–8 hours in half-hour steps; overlaps and the 15-minute cleanup refused, six bands racing for one room and one
  winning; optional staff with the engineer never double booked; weekly and fortnightly series with the taken date
  reported; online booking with the musician count and band name stored.
* `NewIndustryAdditionTests` (2 architecture): the industry's commit touches only allowed files, each documented;
  the allow-list refuses engine, controller, procedure, schema and diary files.
* `Phase14RehearsalRoomsTests` (2 end-to-end, English/light and French/dark): the industries page lists the new
  industry, a band books a room online step by step (4 room choices, 15 lengths, price 120 for 2 h 30 in the large
  room), the owner sees it in the room column with its cleanup; axe on every page; no sideways scroll on a phone.
* The catalogue theories (`IndustryCatalogueTests`, `PublicBookingTests`, `SeedTemplateTests`) include the new
  template; they fill required fields generically.

The first runs found only wrong expectations in the new tests (refusal reason codes, one price, the "any room"
choice). The diary card does not show the band name; see finding 1 in NEW_INDUSTRY_ACCEPTANCE.md.

## Phase 15: Security and production readiness

| | |
|---|---|
| Execution date | 21 Dec 2026 |
| Environment | Cloud workspace, Ubuntu 24.04; .NET SDK 10.0.116; SQL Server 2022 in Docker; Chromium (Playwright, pre-installed); Node.js 22 |
| Build command | `dotnet build Booker.sln` |
| Build result | Succeeded, 0 warnings, 0 errors |
| Test command | `dotnet test --project tests/<project> --no-build` for each project, with `BOOKER_TEST_SQL_ADMIN` and `BOOKER_E2E_CHROMIUM` set; `node --test "tests/js/*.test.mjs"` (20 passed) |
| Result | **701 passed, 0 failed, 0 skipped** |

| Project | Tests | Result |
|---|---|---|
| Booker.UnitTests | 351 | Passed |
| Booker.ArchitectureTests | 51 | Passed |
| Booker.IntegrationTests | 260 | Passed |
| Booker.EndToEndTests | 39 | Passed |

How the result was reached: the full run passed every unit and integration test and found two architecture
failures (the Phase 14 allow-list fix of PR #17 was not yet on this branch, now merged in; and the readiness check
referenced SqlClient from the web layer, now moved to Infrastructure) and four sweep failures (audit action codes
shown in `<code>` matched the untranslated-key check, now ignored). After the fixes the solution was rebuilt and
the architecture project (51), `ProductionReadinessTests` (7) and `Phase15SiteSweepTests` (4) were run again and
passed. Nothing else changed after the full run.

New in Phase 15:

* `SecurityReviewTests` (4 architecture): anonymous actions only in reviewed controllers; `/app` needs a user and
  `/admin` the platform role; antiforgery skipped only on webhooks; `Html.Raw` and redirect targets reviewed.
* `TenantIsolationSweepTests` (1 integration): every business GET and POST with an id, with every id of another
  business; nothing seen, nothing changed.
* `DatabaseSecurityTests` (3 more): app login has CONNECT and `kb_app_executor` only; the role holds only EXECUTE on
  275 `KB_SP_` procedures and the `KB_TT_` types; no dynamic SQL or `EXECUTE AS` in procedures.
* `PaymentReconciliationTests` (2): each of the 11 rules found from crafted rows, other businesses clean, the admin
  page shows issues and refuses owners. Refund and SMS purchase tests end with a clean reconciliation.
* `ProductionReadinessTests` (7): start-up checks, refusal to start, health probes (ready is 503 when the database is
  unreachable), security headers, SMTP sending through a fake SMTP server.
* `MigratorTests` (1 more): `--verify` passes on an up-to-date database and fails (exit 4) when a script is missing.
* `PerformanceTests` (1) and `ConcurrentBookingLoadTests` (1), below.
* `Phase15SiteSweepTests` (4 end-to-end): every page, four theme/language/industry combinations, axe, phone width.
* `LocalizationResourceTests` (1 more): French equals English only for a reviewed list of 38 shared words.

### SQL performance with realistic volumes

Busy business: six staff, two years of diary centred on today, 35,040 appointments with services, allocations,
attendees and history, 20,000 customers; a neighbour business with 11,680 appointments and 10,000 customers.
Median of five requests after a warm-up, through the real application:

| Page or call | Median |
|---|---|
| Dashboard | 68 ms |
| Diary page | 7 ms |
| Diary feed, one day | 23 ms |
| Diary feed, one week | 31 ms |
| Diary feed, six weeks | 98 ms |
| Customer list, first page | 10 ms |
| Customer list, page 200 | 24 ms |
| Customer search by name | 147 ms |
| Customer search by email | 148 ms |
| Diary customer lookup | 146 ms |
| Customer with booking history | 7 ms |
| Availability, one week, six staff | 19 ms |
| Booking into a busy calendar | 17 ms |

Limit in the test: 2 s median. Times are from a small container and vary by a few milliseconds between runs.

### Concurrent booking load

160 bookings released at the same moment: 96 naming one of four stylists (three customers per stylist per hour, eight
hours) and 64 asking for anyone (eight per hour, next day). Exactly 32 named bookings won, one per stylist and hour;
between 8 and 32 "anyone" bookings won (14 in the recorded run); the database held no overlapping active allocations.
About 40 to 100 attempts a second in this container. Four consecutive runs passed.
