# Platform administration and the business dashboard

_Phase 13. Spec §32 (Administration), §33 (Dashboard), §34 (admin navigation)._

## 1. Who can use it

The administration area at `/admin` is for **platform administrators** only: users who hold the Identity role
`PlatformAdministrator` (`KB_UserPlatformRoles`). A business role never gives access, and the signed-in user's
business plays no part. Everyone else is sent to `/access-denied`; anonymous visitors to `/login`.

There is no screen that grants the role. Whoever operates the deployment grants it with the migrator, after the
person has registered:

```bash
dotnet run --project tools/Booker.DbMigrate -- --connection "<deployment connection>" --grant-platform-admin person@example.com
```

`KB_SP_PlatformAdministrator_Grant` adds the role and writes an audit entry; granting twice changes nothing. The role
is read into the sign-in cookie at sign-in, so the person signs out and in again (a removal takes effect when the
security stamp is next validated, within 30 minutes, or at once after a password change).

Signed-in administrators see **Platform administration** in the account menu.

## 2. Pages

| Page | What it does |
|---|---|
| `/admin` Overview | Platform statistics counted from the data (last 30 days): businesses, users, bookings, online bookings, SMS sent and credits held, paid and at-risk subscriptions, failed Stripe events and notifications; businesses per plan |
| `/admin/businesses` | Every business, newest first, searchable by name, booking page or owner email; plan, subscription status, appointments, SMS credits |
| `/admin/businesses/{id}` | Profile, team, subscription (read-only: plans change only through Stripe), usage against limits, SMS wallet with an **audited correction** (reason required, one-time form key), **exceptions to the plan** (entitlement overrides with a reason and optional expiry) and the business's audit history |
| `/admin/industries` | Business categories and industries, with their default template and number of businesses; offer or stop offering to new businesses |
| `/admin/templates` | Upload a template file (validated against TEMPLATE_SCHEMA) as a draft or published at once; publish, retire, download any version |
| `/admin/plans` | How plans are offered (order, pricing page, recommended, default for new businesses), **what each plan includes** (every feature × plan) and **prices** (add a new Stripe price; the old one stays as legacy) |
| `/admin/sms-pricing` | SMS credit packages (credits, order, shown, can be bought, recommended), their prices per currency (each a Stripe one-time price), and SMS usage by business |
| `/admin/transactions` | Stripe transactions across the platform (subscription invoices, SMS purchases, customer payments) and Stripe webhook events, with **Process again** for failed or dead events |
| `/admin/logs` | The audit history (filter by business or action prefix, paged) and notifications that could not be sent |

## 3. Rules

* **Every change is audited** by the stored procedure that makes it, in the same transaction, with actor kind
  `PlatformAdmin` and the before and after values where they exist (ADR-092). Business-side procedures reused by
  the admin pages (overrides, wallet adjustments, template publish and retire) keep their own audit entries.
* **No silent financial bypass.** Wallet corrections need a reason and go to the immutable credit ledger; prices
  need a real Stripe price id; plans are never changed by hand (Stripe owns subscriptions) — an exception for one
  business is an entitlement override with a reason.
* **Prices are versions, never edits** (ADR-094). Adding a plan price makes the previous active price inactive and
  legacy, so existing subscribers keep paying it until they change plan; new checkouts use the new price. SMS
  package prices work the same way. A Stripe price id is used by one row only.
* **Configuration never overwrites an administrator's price** (ADR-095). At start-up `StripePriceSync` links the
  configured Stripe prices only to active prices that have none, or the same one.
* **Entitlement changes reach businesses quickly** (ADR-093). Saving a plan feature drops every cached entitlement
  on the server that made the change; other servers pick it up when their five-minute cache entries expire.
  Limits going down never delete anything; staff and resources beyond the limit stop being bookable the next time
  limits are applied for that business.
* **New industries are configuration.** A template file that lists new industries adds them; nothing in the
  booking engine changes (the core architectural test, Phase 14). New plan *codes* and new feature keys still need
  their display text in the resource files, so they are not created from the screens.

## 4. The business dashboard

`/app` shows, for members who can see appointments (spec §33), figures calculated from the business's own data by
`KB_SP_Dashboard_GetSummary`:

* appointments today and still to come, the next seven days, pending confirmations (with a **Confirm** button for
  those who can manage appointments), cancellations in the last seven days and today;
* **staff utilisation today**: booked service time against today's working hours (weekly availability for the
  local weekday, less breaks and time off), worked out in C# because availability is in local time. It is left
  empty, not zero, when nobody is scheduled;
* today's appointments, staff working today with their load, recent booking activity;
* the plan and its usage, the SMS balance and the low-balance warning (Phase 12).

Today is the business's local day, converted to UTC with its time zone, so it is right across clock changes.
Empty states say so in words; there are no charts.

## 5. Limitations

* There is no screen to grant or remove the administrator role (the migrator grants it).
* Suspending or closing a business, refunds and changing a business's plan by hand are not offered.
* The audit history is read-only and kept forever; there is no export yet.
* Template versions are uploaded as files; a visual Industry Template Designer is future work (spec §32).
