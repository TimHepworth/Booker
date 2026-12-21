# Booker SMS Credits, Wallet and Reminders

| | |
|---|---|
| Document status | Phase 0 design, awaiting review. Implemented in Phases 11–12 |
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

## 5. Reminders and messages

* Businesses configure reminder rules (`KB_SmsReminderRules`): enabled, lead times (defaults
  24 h and 2 h), channel, templates per culture, optional sender id, and customer contact
  preferences.
* Event flow: booking procedures write `AppointmentCreated/Rescheduled/Cancelled/StatusChanged`
  to `KB_OutboxEvents` → the notification scheduler creates or cancels `KB_NotificationQueue`
  rows with idempotency key `{tenant}:{appointment}:{rule}:{channel}:{scheduledForUtc}` → the
  dispatch worker sends when due.
* **Immediately before sending**, the worker re-reads the appointment. It skips if the
  appointment is cancelled, moved (its replacement notification exists), in the past, or the
  customer opted out.
* Message types initially: confirmation, reminder, cancellation, rescheduling. **Transactional
  only**; marketing is out of scope.
* Content never includes internal notes, confidential service names (`ConfidentialDetails`
  capability) or health information. Templates use safe tokens: `{BusinessName}`, `{Date}`,
  `{Time}`, `{StaffFirstName}`, `{ManageLink}`.
* Language: the customer's preferred culture, else the tenant default.
* Status tracking: Pending → Submitted → Sent → Delivered / Failed / Undelivered, from the
  provider's status callbacks (`/webhooks/sms/twilio`, signature-validated).

---

## 6. Low balance and failed reminders

* Default thresholds 50, 20 and 0 credits; configurable per tenant.
* After any balance change, `KB_SP_SmsBalanceNotification_Evaluate` finds thresholds that were
  crossed downward and are **armed**, disarms them and queues an **email** plus a dashboard
  warning ("Your SMS balance is running low. You have 20 credits remaining.") with a direct
  purchase link. SMS credits are never used for these alerts.
* Thresholds re-arm when the balance rises above them (after a top-up), so alerts are not
  repeated and are not lost.
* If a reminder can't be sent for lack of credits: the queue item is marked
  `FailedInsufficientCredits`, the business is notified (email + dashboard), no negative balance
  is created, the item is not silently discarded, and it is **not** sent after a later top-up if
  its send window has passed (default: a reminder is stale once less than half of its lead time
  remains).

---

## 7. Automatic top-up

* Disabled by default. Only a BusinessOwner can enable it, which records consent (user, time,
  wording version) in `KB_SmsSettings`.
* Enabling runs a Stripe Checkout in `setup` mode (or reuses the saved subscription payment
  method with explicit consent) to save a payment method for off-session use.
* Settings: trigger threshold, package, payment method, monthly spending limit, maximum
  automatic purchases per month, notification preferences.
* When available credits fall below the threshold, a job (`AutoTopUpCheck`) with idempotency
  key `autotopup:{tenant}:{yyyy-MM}:{sequence}` checks limits and creates an off-session
  PaymentIntent on the platform account. Only one auto top-up can be in flight per tenant
  (`KB_SmsCreditPurchases` filtered unique index on `IsAutomatic = 1 AND Status = Pending`).
* Credits are added by the `payment_intent.succeeded` webhook only. On failure (for example
  authentication required), auto top-up pauses and the owner is emailed to update the payment
  method.
* Can be disabled at any time; disabling cancels pending checks but not payments already
  succeeded.

---

## 8. Provider abstraction

```csharp
public interface ISmsProvider
{
    string ProviderCode { get; }
    Task<SmsSubmitResult> SubmitAsync(SmsSubmitRequest request, CancellationToken ct);
    Task<SmsStatusResult> GetStatusAsync(string providerMessageId, CancellationToken ct);
    bool TryParseStatusCallback(HttpRequest request, out SmsStatusCallback callback); // Web adapter
}
```

Twilio is the first implementation (Infrastructure). Provider-specific behaviour (smart encoding
off, status callback URL, sender id rules) stays inside the adapter. A `LoggingSmsProvider` that
writes to the database instead of sending is used in Development and tests.
