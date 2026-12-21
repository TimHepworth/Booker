# Booker Pricing, Plans and Entitlements

| | |
|---|---|
| Document status | Phase 0 design, awaiting review. Implemented in Phases 9–10 |
| Related | [ARCHITECTURE.md](ARCHITECTURE.md) §9–10, [DATABASE.md](DATABASE.md) §4.9, [SMS.md](SMS.md) |

All prices in this document are the specification's **proposed launch prices**. They are seed
data in `KB_SubscriptionPlanPrices` and Stripe, never constants in code. EUR prices must be set
explicitly in Stripe; Booker never converts currencies or invents exchange rates (spec §21).

---

## 1. Plans

| Plan code | Monthly (GBP) | Annual (GBP) | Public | Notes |
|---|---|---|---|---|
| `Free` | £0 | £0 | yes | Default for every new tenant, no card required |
| `Standard` | £5.99 | £59.99 | yes | Highlighted as recommended |
| `Professional` | £12.99 | £129.99 | yes | |

EUR prices: to be decided by Tim and created in Stripe; rows are added with `CurrencyCode = EUR`.
Until then, EUR tenants see GBP prices only if Tim decides that is acceptable (open question P1).

Existing subscribers keep their price when list prices change: old `StripePriceId` rows are
marked `IsLegacy = 1, IsActive = 0` and remain valid for existing subscriptions.

---

## 2. Features and seed values

| FeatureKey | Type | Free | Standard | Professional |
|---|---|---|---|---|
| `MaximumStaff` | Limit | 1 | 5 | unlimited* |
| `MaximumLocations` | Limit | 1 | 1 | unlimited* |
| `MonthlyAppointments` | Limit | 50 | unlimited* | unlimited* |
| `MaximumBookableResources` | Limit | 1 (see §3) | unlimited* | unlimited* |
| `AllDiaryViews` (month, agenda, resource columns beyond 1) | Boolean | no (day/week) | yes | yes |
| `PublicOnlineBooking` | Boolean | yes | yes | yes |
| `AllIndustryTemplates` | Boolean | yes | yes | yes |
| `PrepaidSmsReminders` | Boolean | yes | yes | yes |
| `EmailReminders` (automated) | Boolean | no | yes | yes |
| `RecurringAppointments` | Boolean | no | yes | yes |
| `GroupBookings` | Boolean | no | yes | yes |
| `ResourceScheduling` | Boolean | no (see §3) | yes | yes |
| `StripeCustomerPayments` | Boolean | no | yes | yes |
| `Deposits` | Boolean | no | yes | yes |
| `WaitingLists` | Boolean | no | yes | yes |
| `SessionPackages` | Boolean | no | yes | yes |
| `StandardReports` | Boolean | no (basic dashboard) | yes | yes |
| `AdvancedReports` | Boolean | no | no | yes |
| `AdvancedPermissions` | Boolean | no | no | yes |
| `CustomBranding` | Boolean | no | no | yes |
| `AdvancedResourceManagement` | Boolean | no | no | yes |
| `ApiAccess` | Boolean | no | no | yes |
| `PrioritySupport` | Boolean | no | no | yes |

\* Unlimited is stored as `NULL` and is subject to fair use. Fair-use thresholds are monitored
(admin report), not enforced automatically.

Customers are unlimited on every plan, subject to fair use. English/French and all themes are
not entitlements; they are always available.

Plan names never appear in application logic. Code asks "is `RecurringAppointments` enabled?"
or "what is the `MaximumStaff` limit?".

---

## 3. Free plan and resource-based industries (P2, decided)

The specification gives Free "All industry templates" but puts "Resource scheduling" in
Standard. Taken literally, a single-room studio, a rehearsal room or a one-bay garage could
choose its template on Free but not take a booking.

**Rule (accepted by Tim, 20 Dec 2026, ADR-029):** the Free plan may use **one bookable resource as
the diary column**, mirroring its one staff member (`MaximumBookableResources = 1`).
`ResourceScheduling` (Standard) unlocks multiple resources and bookings that need staff **and**
resources together. This keeps every template genuinely usable on Free, and keeps the upgrade
path clear.

---

## 4. Monthly appointment usage accounting

Rules (spec §22):

1. **Period**: calendar month in the tenant's time zone. `PeriodStartLocalDate` = the first day
   of the month.
2. **What counts**: each new appointment record created in the period, whatever its date. One
   group session counts once; attendees added to it do not count.
3. **Edits, reschedules, resizes and status changes** never count.
4. **Cancelling or deleting does not refund usage.** Otherwise create-and-cancel would bypass
   the limit.
5. **Temporary payment reservations** count only when confirmed. A reservation that expires
   does not count (as built: `MonthlyAppointmentQuotaGuard` consumes the quota when a reservation's status
   changes from `Reserved` to anything but `Cancelled`, in the same transaction; ADR-068).
6. **Recurring occurrences**: each materialised occurrence counts as one appointment in the
   month it is materialised. Recurrence is not available on Free (the only plan with a
   monthly limit), so in practice this only matters after a downgrade: then existing future
   occurrences remain, and the horizon extension job stops materialising new occurrences once
   the limit is reached, recording a visible warning (as built: the refused date is stored as a series
   exception with reason `Subscription.LimitReached.MonthlyAppointments`).
7. **Atomicity**: `KB_SP_SubscriptionUsage_Consume` locks the tenant's counter row with
   `UPDLOCK, HOLDLOCK` inside the booking transaction. If the booking fails or rolls back, the
   usage is not consumed.
8. Businesses see current usage (for example "37 of 50 appointments this month") on the
   dashboard and billing page.

---

## 5. Upgrades, downgrades and failures

> **As built in Phase 9 (ADR-071, ADR-072):** after a plan change the first staff and resources in sort order
> stay bookable and the rest are made not bookable (audited); the owner can swap them. Extra locations stay open
> but none can be added. Grace periods and cancellations fall back to Free without a database write; Stripe
> drives the subscription rows from Phase 10.
>
> **As built in Phase 10 (ADR-075, ADR-076):** `/app/billing` starts Checkout for a business with no live Stripe
> subscription and sends every other change (upgrade, downgrade, monthly or annual, card, cancellation, invoices) to
> the Stripe Customer Portal, whose plan-change and proration settings are configured in the Stripe dashboard.
> `past_due` maps straight to `GracePeriod` (14 days, `Stripe:GraceDays`); the plan changes only when the verified
> webhook is processed, and the remediation above runs then. Price ids are configuration (`Stripe:Prices`), so a new
> price can be introduced while existing subscribers stay on their legacy price.

* **Upgrade**: Stripe Checkout (new subscription) or Customer Portal (existing). Entitlements
  change only when the verified webhook updates `KB_TenantSubscriptions`.
* **Downgrade**: takes effect at period end (Stripe schedule). Data is never deleted. If a
  limit is exceeded, for example 4 staff on Free:
  * all existing records remain visible and editable;
  * operations that increase usage are blocked (adding staff, enabling a 2nd location);
  * the owner picks which staff remain **bookable** within the limit; others stay in history
    and reports but can't take new bookings;
  * disabled capabilities (for example recurrence) keep existing data; new use is blocked;
  * a remediation banner explains what to do and links to upgrade.
* **Failed payment**: subscription becomes `PastDue`, then `GracePeriod` (default 14 days,
  configurable) with full access and warnings. After grace, the tenant falls back to Free
  entitlements (not suspension), with the same data-preservation rules.
* **Cancellation**: at period end, back to Free. Nothing is deleted.

---

## 6. Pricing page

* Three cards from `KB_SP_SubscriptionPlan_ListPublic` (prices, currency, interval).
* Monthly/annual toggle; annual shows the effective monthly price and saving, calculated from
  configured prices.
* Standard is highlighted because its plan row has `IsRecommended = 1`.
* Feature comparison table generated from `KB_SubscriptionPlanFeatures` and translated feature
  names.
* States clearly: no booking commissions, SMS credits bought separately on every plan, Stripe
  processing fees apply to customer payments.
* No claims of being the cheapest unless competitor pricing is verified.

---

## 7. SMS credit packages (summary)

Defined in [SMS.md](SMS.md) §2. Proposed GBP prices: 50 for £3.00, 100 for £5.50, 250 for
£12.50, 500 for £22.50, 1000 for £40.00, 2500 for £87.50. They must be validated against actual
provider costs before launch.

Since Phase 11 they are seeded into `KB_SmsCreditPackagePrices` (GBP only) and sold through Stripe Checkout with
one Stripe price per package, linked from `Sms:Prices` configuration. The page shows the price per credit and the
saving against the smallest package (8% to 41% with these prices). EUR prices are added as rows with their own
Stripe prices (P1).

---

## 8. Open pricing questions

| # | Question | Proposed default |
|---|---|---|
| P1 | EUR plan and SMS package prices | Tim to set explicit EUR prices in Stripe before French launch |
| P2 | Free plan and resources (§3) | One bookable resource on Free |
| P3 | Grace period length after failed payment | 14 days |
| P4 | Annual plan refunds on downgrade | Downgrade at period end, no proration refunds |
