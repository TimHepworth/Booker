# Booker SMS Credits, Wallet and Reminders

| | |
|---|---|
| Document status | Implemented in Phases 11 (wallet, purchases) and 12 (messages, alerts, automatic top-up) |
| Related | [ARCHITECTURE.md](ARCHITECTURE.md) §11, [DATABASE.md](DATABASE.md) §4.11, [PRICING.md](PRICING.md) |

---

## 1. Principles

* SMS is available on **all** plans. Credits are bought in advance, independent of the
  subscription, never expire under the initial policy, and survive downgrades.
* All purchases go through Stripe Checkout (one-time prices) or off-session PaymentIntents for
  automatic top-up. **Credits are added only after verified payment** (webhook), never on the
  browser redirect.
* The wallet is a ledger. Balances change only inside `KB_SP_SmsWallet_*` procedures.
* The SMS subsystem is independent of the booking engine. It reacts to booking events from the
  outbox and never changes booking logic (spec §47).

---

## 2. Packages

Seed data (`KB_SmsCreditPackages`, `KB_SmsCreditPackagePrices`); admin-configurable quantities,
prices, currencies, visibility, recommended flag and availability.

| Code | Credits | Proposed GBP | Price per credit |
|---|---|---|---|
| `Sms50` | 50 | £3.00 | 6.0p |
| `Sms100` | 100 | £5.50 | 5.5p |
| `Sms250` | 250 | £12.50 | 5.0p (recommended) |
| `Sms500` | 500 | £22.50 | 4.5p |
| `Sms1000` | 1000 | £40.00 | 4.0p |
| `Sms2500` | 2500 | £87.50 | 3.5p |

Quantity discounts are expressed by the package prices themselves (each package has its own
Stripe one-time price). The UI shows the per-credit price and the saving against the smallest
package, calculated from configured prices.

**Before launch**: compare against actual provider cost per segment for UK and French
destinations (Twilio pricing changes; French numbers cost noticeably more than UK). The admin
SMS report shows margin per destination country so prices can be adjusted.

---

## 3. Wallet ledger

### 3.1 State

`KB_SmsWallets` (one row per tenant, created with the tenant):

* `AvailableCredits`: can be reserved now.
* `ReservedCredits`: held for messages being sent.
* `LifetimePurchased`, `LifetimeConsumed`: reporting.
* Constraints: `CHECK (AvailableCredits >= 0)`, `CHECK (ReservedCredits >= 0)`.

`KB_SmsCreditTransactions` is append-only (no update/delete procedures, no table permissions for
the app, and a guard trigger). Each entry records deltas and the resulting balances, so
`AvailableAfter` of the latest entry always equals the wallet's `AvailableCredits`.
`KB_SP_SmsWallet_Reconcile` verifies `SUM(deltas) = balances` and is run nightly and in tests.

### 3.2 Operations (as built, Phase 11)

| Procedure | Effect on Available / Reserved | Idempotency key |
|---|---|---|
| `KB_SP_SmsCreditPurchase_Complete` (purchase, auto top-up) | +n / 0 | `purchase:{StripeCheckoutSessionId}` |
| `KB_SP_SmsWallet_Reserve` | −n / +n | `reserve:{Reference}` |
| `KB_SP_SmsWallet_Consume` | 0 / −n | `consume:{Reference}` |
| `KB_SP_SmsWallet_Release` | +n / −n | `release:{Reference}` |
| `KB_SP_SmsWallet_SettleUsage` (billed count, §4.3) | ±d / 0, extra beyond the balance recorded as `ProviderVarianceAbsorbed` | `usage:{Reference}` |
| `KB_SP_SmsWallet_Adjust` (platform administrators) | ±n / 0, never below 0, reason and actor required, audited | `adjust:{key}` |
| `KB_SP_SmsCreditPurchase_ApplyRefund` | −up to n / 0, shortfall recorded | `refund:{PaymentIntentId}:{total}` |
| `KB_SP_SmsWallet_ReleaseExpired` (worker) | +n / −n per expired reservation | `release:{Reference}` |

`Reference` identifies the message (Phase 12 uses the SMS message id). Reservations expire after
`Sms:ReservationMinutes` (default 60); the SMS wallet worker returns expired holds every minute and reconciles all
wallets every six hours, logging any mismatch.

Every procedure:

1. Locks the wallet row (`UPDLOCK, ROWLOCK, HOLDLOCK`).
2. Checks the idempotency key. Same key and same payload → returns the original result with no
   change. Same key, different payload → error 53002.
3. Checks the invariant (for reserve: `AvailableCredits >= n`, else error 53001).
4. Inserts the ledger entry and updates the wallet in the same transaction.

This prevents negative balances, duplicate credits, duplicate debits, cross-tenant transactions
(tenant on every key) and races (row lock). Integration tests race 50 reservations against a limited balance,
20 identical reservations, and consumes against releases of one reservation (`SmsWalletTests`), and apply one
paid Checkout session 20 times at once (`SmsCreditPurchaseTests`).

The `SmsBalanceChanged` outbox event for low-balance alerts is added with the alerts in Phase 12.

### 3.3 Refunds

If Booker refunds an SMS purchase through Stripe, `charge.refunded` triggers a
`RefundAdjustment` that removes **up to** the refunded credits from `AvailableCredits`. If some
were already used, the shortfall is recorded on the purchase for admin review; the balance never
goes negative.

---

## 4. Segments and credits

**One credit = one billable SMS segment.**

### 4.1 Encoding

`SmsSegmentCalculator` (Domain, pure, fully unit-tested):

1. If every character is in the GSM 03.38 basic set or extension table → **GSM-7**.
   Extension characters (`^ { } \ [ ] ~ | €` and form feed) count as **2** septets.
2. Otherwise → **UCS-2**. Characters outside the BMP (most emoji) count as **2** UCS-2 units.

| Encoding | Single segment | Per segment when concatenated |
|---|---|---|
| GSM-7 | 160 septets | 153 septets |
| UCS-2 | 70 units | 67 units |

Concatenated messages never split an extension character pair or a surrogate pair across
segments; the calculator accounts for this.

### 4.2 French text

The GSM basic set includes `à é è ù ì ò ü Ç É æ` but **not** `â ê î ô û ë ï ÿ ç œ` or the
upper-case forms `À È Ê Î Ô Û Œ` (lowercase `ç` is absent in the official table, only `Ç` is).
The calculator uses the official GSM 03.38 table, not this summary. A French message with any of these switches to
UCS-2, which more than halves the characters per segment. Consequences:

* The template editor and send preview show **character count, encoding, segment count and
  estimated credits** live (spec §26), and highlight the characters that forced UCS-2.
* Default French templates are written to stay within 2 UCS-2 segments.
* Twilio "Smart Encoding" (which silently replaces some characters) is **disabled**, so the
  estimate matches what is billed. If it were enabled the estimate would be wrong.

### 4.3 Reservation and reconciliation

1. Before submission: estimate segments, `ReserveCredits(n)`. If insufficient, the message is
   not sent (section 6).
2. Submit to the provider.
3. Provider accepted: `ConsumeCredits` for the estimate. Provider rejected before charging (for
   example invalid number at the API): `ReleaseCredits`.
4. Delivery callback or message fetch reports the billed segment count `b`:
   * `b = n`: done.
   * `b < n`: release the difference as a `Release` entry.
   * `b > n`: consume the extra from `AvailableCredits` up to what is available. Any remainder
     is recorded as `ProviderVarianceAbsorbed` (zero-delta ledger entry with a note), absorbed
     by the platform and surfaced in admin reports. The balance never goes negative.
5. Delivery failures after the provider charged are **not** refunded automatically (spec §26).
   Undelivered status is shown to the business.

---

## 5. Reminders and messages (as built, Phase 12)

### 5.1 What a business sets

`/app/sms/settings` (permission `Sms.Purchase`, every plan; spec §27):

* **Which messages go out**: booking confirmation, reminders, appointment moved, appointment cancelled. Every kind
  is **off** until the business switches it on (`KB_SmsSettings`), so no business spends credits by surprise.
* **Reminder lead times** (`KB_SmsReminderRules`): half an hour to 7 days, at most five, defaults 24 h and 2 h.
  Removing a rule withdraws its pending reminders.
* **Wording** in English and French per kind (`KB_NotificationTemplates`; a `NULL` tenant row is the platform
  default, a tenant row overrides it; saving the default text or an empty body removes the override). Tokens:
  `{BusinessName}`, `{Date}`, `{Time}`, `{StaffFirstName}`, `{CustomerFirstName}`. An unknown token is left as
  written so the owner sees it in the preview. There is no `{ManageLink}` token yet (section 9).
* **Live preview** (spec §26): as the owner types, the server renders the template with a sample appointment
  (next Tuesday 14:30, business time zone) and returns characters, encoding, segments and credits, and the
  characters that forced Unicode. Requests are debounced and stale answers ignored (`sms-preview.js`).
* **Sender id** (optional): 3–11 letters, digits or spaces with at least one letter; otherwise the configured
  Twilio number or Messaging Service sends.
* **Customer consent and language**: the existing customer `SmsReminders` flag (default on, editable on the
  customer page) and `PreferredCulture`. French if the customer's language is French, otherwise the business's
  language if French, otherwise English. A customer with no valid mobile number, archived or opted out gets nothing.

### 5.2 Flow

```
booking procedures ──► KB_OutboxEvents ──► KB_SP_Notification_ScheduleFromOutbox ──┐
                                                                                     ├─► KB_NotificationQueue ──► NotificationDispatcher ──► ISmsProvider
KB_Appointments + rules ──► KB_SP_Notification_PlanReminders (48 h horizon) ────────┘            │                       │
                                                                                     KB_SmsMessages ◄─┘        status callback / status check
```

* `NotificationWorker` (Web, every 30 s, `Booker:Jobs:NotificationIntervalSeconds`) calls
  `SmsAutomationService.RunOnceAsync`: outbox → queue, plan reminders, low-balance check, automatic top-ups,
  send what is due, check messages with no final status. Every step is a stored procedure or the dispatcher and
  is safe to repeat or to run on several instances (application locks on the scheduler and planner; queue claims
  with `UPDLOCK, READPAST` and a lease).
* **Outbox events**: `AppointmentCreated` (Pending/Confirmed), `AppointmentStatusChanged` from `Reserved` (a paid
  hold confirmed) and `AttendeeAdded` queue a confirmation; `AppointmentCancelled` and `AttendeeCancelled` a
  cancellation; `AppointmentRescheduled` a "moved" message. Cancel, move, status change, expiry and attendee
  cancellation withdraw pending reminders that no longer match. Events older than a day send nothing.
* **Reminders** are planned set-based for appointments within the horizon: one per active rule and attending
  customer, idempotency key `sms:rem:{tenant}:{appointment}:{rule}:{customer}:{start}`, so a moved appointment
  gets new reminders and the old keys never match again. A reminder is **never planned once stale**, that is
  once less than half its lead time remains (a 24 h reminder for a booking made 6 h ahead is not sent).
* **Immediately before sending** (`NotificationDispatcher.SkipReason`): the kind is still on, the rule still
  exists, the appointment exists and is Pending or Confirmed (a cancellation message excepted), the customer
  still attends, the start time is the one queued, the appointment has not started, the message is not stale
  (reminders at half the lead time, other kinds at the start), the customer still accepts SMS and has a valid
  number. Otherwise the item is `Skipped` with the reason.
* **Sending** (section 4.3): render, calculate segments, create the `KB_SmsMessages` row (one per queue item),
  **reserve** credits (reference `sms:{message}:{attempt}`), mark `Submitting`, submit. Accepted → `Submitted`
  and **consume**. Provider unavailable (network, 429, 5xx, credentials) → **release**, retry with backoff up to
  5 attempts. Refused (invalid number, opted out) → **release**, `Failed`. A message found `Submitting` after a
  crash is failed and its credits returned rather than risk sending twice.
* **Statuses** (spec §27): Pending → Submitted → Sent → Delivered / Failed / Undelivered, recorded with every
  provider event in `KB_SmsDeliveryEvents`; a status never moves backwards. Callbacks arrive at
  `/webhooks/sms/{provider}`; messages with no final status after 10 minutes are asked about (up to 3 days).
* **Billed segments** are settled once the status is final (`SettleUsage`): Twilio's `num_segments`, or **0** for
  `failed` (Twilio does not charge a message that never left). `undelivered` was charged and is **not refunded**
  (spec §26).
* **Content**: transactional only; templates carry no internal notes or service details. Logs hold ids, never
  numbers or text.

---

## 6. Low balance and failed messages (as built, Phase 12)

* Thresholds per business in `KB_SmsBalanceNotifications` (defaults 50, 20 and 0; up to five, 0–100 000,
  editable on the settings page).
* `KB_SP_SmsBalanceNotification_EvaluateAll` runs every pass, set-based: thresholds the balance has risen above
  are **re-armed**; armed thresholds it has fallen to are disarmed and **one email** per business is queued
  (the lowest threshold crossed, the balance, a link to `/app/sms`). Never an SMS, so no credits are used.
* The **dashboard** and the SMS settings page show a warning while the balance is at or below a threshold, once
  the business has any SMS kind switched on, with a purchase link and the number of messages not sent for lack
  of credits in the last 7 days.
* A message that cannot be reserved is `FailedInsufficientCredits` (the message row is `Failed`, `NoCredits`):
  nothing is sent, the balance never goes negative, the item stays visible in recent messages, the owners get one
  "messages not sent" email per day at most, and it is **never sent after a later top-up** (it would be stale).

---

## 7. Automatic top-up (as built, Phase 12)

* **Off by default** (spec §29). The owner saves a card through Stripe Checkout in **setup mode** on the platform
  account (`/app/sms/settings/card`); the verified `checkout.session.completed` webhook stores the payment method
  (`KB_SP_SmsAutoTopUp_SetPaymentMethod`). Switching on needs that card and an explicit authorisation tick;
  consent time, user and wording version (`2026-12-v1`) are recorded and audited.
* Settings: trigger level, package (one with a Stripe price), monthly spending limit (at least one package),
  maximum top-ups per month, email after each top-up. Can be switched off at any time.
* `KB_SP_SmsAutoTopUp_Begin` finds businesses below their level with no automatic purchase in flight (filtered
  unique index `UX_KB_SmsCreditPurchases_OneAutoPending`), checks this calendar month's count and spending (UTC)
  and inserts a `Pending` automatic purchase. `SmsAutomationService` charges it off-session
  (`PaymentIntent`, `off_session`, `confirm`, idempotency key `kb-autotopup-{tenant}-{purchase}`).
* Credits are added **only** by the `payment_intent.succeeded` webhook, after re-fetching the intent and checking
  amount and currency (`purchase:{intent}` ledger key, `AutoTopUp` kind). A decline or a card that needs the
  cardholder (`requires_payment_method`, `requires_action`, `canceled`) closes the purchase, **pauses** automatic
  top-up and emails the owners; saving the settings again resumes it. Stripe unreachable closes the attempt and
  the next pass tries again.

---

## 8. Provider abstraction (as built, Phase 12)

```csharp
public interface ISmsProvider
{
    string ProviderCode { get; }
    Task<SmsSubmitResult> SubmitAsync(SmsSubmitRequest request, CancellationToken ct);
    Task<SmsStatusResult> GetStatusAsync(string providerMessageId, CancellationToken ct);
    bool TryParseStatusCallback(Uri url, IReadOnlyDictionary<string, string> form, string? signature, out SmsStatusResult status);
}
```

* **Twilio** (`TwilioSmsProvider`, Infrastructure, plain `HttpClient`): `POST /2010-04-01/Accounts/{sid}/Messages.json`
  with `To`, `Body`, `From` (sender id or `Sms:Twilio:FromNumber`) or `MessagingServiceSid`, `StatusCallback` and
  `SmartEncoded=false`. Error 21610 marks the customer as opted out (`SmsReminders` off). Callbacks are checked
  with `X-Twilio-Signature` (HMAC-SHA1 over the URL Booker gave, built from `Notifications:PublicBaseUrl`, and the
  sorted form) and the account sid.
* Used when `Sms:Twilio:AccountSid` is set. Credentials come from configuration or environment secrets only
  (`Sms__Twilio__AccountSid`, `Sms__Twilio__AuthToken`, `Sms__Twilio__FromNumber` or
  `Sms__Twilio__MessagingServiceSid`), never source control.
* Otherwise `DevelopmentSmsProvider` keeps the last 200 messages in memory and reports them delivered; nothing
  leaves the machine. Tests use a scripted `FakeSmsProvider`.

---

## 9. Not yet built

* A `{ManageLink}` token (the public manage link is signed in the Web layer; it would need a data-protection
  service the dispatcher can call).
* Email reminders to customers (the queue and templates support an Email channel; only business emails are sent).
* An admin view of messages, failures and provider variance (Phase 13).
