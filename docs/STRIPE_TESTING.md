# Testing Stripe and Twilio (Phases 10 to 12)

Booker's Stripe code is tested at two levels:

1. **Automated tests (every build).** The integration and end-to-end suites replace the Stripe API with
   `FakeStripe` (`tests/Booker.IntegrationTests/FakeStripe.cs`), an in-memory Stripe that answers the three gateway
   ports. Webhooks go through the real endpoints, signed with test secrets exactly as Stripe signs them, and the
   real `StripeWebhookVerifier`, inbox, worker step and stored procedures handle them. These tests cover signature
   checks, duplicates, out-of-order events, grace periods, downgrades, Connect onboarding, deposits and full
   payments, cancel and expiry, late payments and refunds. They need no Stripe account and no network.
2. **Stripe test mode (before a release).** The same flows against Stripe's test API with the Stripe CLI, using
   the steps below. This needs test keys and outbound access to `api.stripe.com`.

Never commit keys or webhook secrets. They are environment configuration only.

## 1. Configuration

Booker reads the `Stripe` section. Set these as environment variables (or user secrets in development):

| Setting | Example | Notes |
|---|---|---|
| `Stripe__SecretKey` | `sk_test_...` | Turns billing and payments on |
| `Stripe__PlatformWebhookSecret` | `whsec_...` | Secret of the platform endpoint (or of `stripe listen`, below) |
| `Stripe__ConnectWebhookSecret` | `whsec_...` | Secret of the Connect endpoint |
| `Stripe__Prices__0__Plan` … `__Currency`, `__Interval`, `__PriceId`, `__ProductId` | `Standard`, `GBP`, `Month`, `price_...`, `prod_...` | One entry per plan, currency and interval |
| `Sms__Prices__0__Package` … `__Currency`, `__PriceId`, `__ProductId` | `Sms250`, `GBP`, `price_...`, `prod_...` | One entry per SMS credit package and currency (one-time prices) |
| `Stripe__GraceDays` | `14` | Grace period after a failed payment |
| `Stripe__ApplicationFeeBasisPoints` | `0` | Platform fee on customer payments (default 0) |
| `AppUrls__PublicBaseUrl` | `https://localhost:5001` | Where Stripe sends people back |

## 2. Products and prices in test mode

```bash
stripe login                                # once, opens the browser
stripe products create --name "KeyBooker Standard"
stripe prices create --product prod_... --currency gbp --unit-amount 599  --recurring[interval]=month
stripe prices create --product prod_... --currency gbp --unit-amount 5999 --recurring[interval]=year
stripe products create --name "KeyBooker Professional"
stripe prices create --product prod_... --currency gbp --unit-amount 1299  --recurring[interval]=month
stripe prices create --product prod_... --currency gbp --unit-amount 12999 --recurring[interval]=year
```

Put the four price ids in `Stripe:Prices`. In the dashboard (test mode), turn on the Customer Portal and allow
plan changes between these prices, payment method updates, invoice history and cancellation. Turn on Connect
(Standard accounts).

## 3. Forwarding webhooks

Run Booker, then in two terminals:

```bash
stripe listen --forward-to https://localhost:5001/webhooks/stripe/platform --skip-verify
stripe listen --forward-connect-to https://localhost:5001/webhooks/stripe/connect --skip-verify
```

Each command prints a `whsec_...` signing secret: use the first for `Stripe__PlatformWebhookSecret` and the second
for `Stripe__ConnectWebhookSecret`, then restart Booker.

## 4. Scenarios and what to check

| # | Scenario | Steps | Expected |
|---|---|---|---|
| 1 | Subscribe | `/app/billing`, choose Standard monthly, pay with `4242 4242 4242 4242` | The return page waits, then shows "Payment confirmed"; `/app/plan` shows Standard; the invoice is listed |
| 2 | Redirect alone | Start Checkout, then open `/app/billing?checkout=success` without paying | Still Free; the page keeps waiting |
| 3 | Duplicate event | `stripe events resend evt_...` for the `checkout.session.completed` | 200; no second subscription row or `StripeSync` event |
| 4 | Upgrade, downgrade, cancel | "Manage subscription" opens the Customer Portal; change to Professional, then Standard; cancel | The plan follows each change after its webhook; nothing is deleted; extra staff become not bookable on a downgrade |
| 5 | Failed renewal | Create the subscription on a test clock with card `4000 0000 0000 0341` (attaches, then fails), and advance the clock past the period end in the dashboard | Status "Grace period" with an end date 14 days ahead; full access continues |
| 6 | Bad signature | `curl -X POST https://localhost:5001/webhooks/stripe/platform -H "Stripe-Signature: t=1,v1=00" -d '{}' -k` | 400; nothing stored |
| 7 | Connect | `/app/payments`, "Connect with Stripe", complete test onboarding | Back on the page: "ready to take payments" once `card_payments` is active |
| 8 | Deposit | A tailoring business sets a 20% deposit; book on `/book/{slug}` and pay with `4242…` | Redirected to Stripe; the return page waits, then shows the booking; the payment is listed for the owner; the charge is on the connected account with no application fee |
| 9 | Cancel at Stripe | Start a paid booking and press Stripe's back link | "Your booking was not completed"; the time is free again |
| 10 | Hold expiry | Start a paid booking and leave Stripe open for 16 minutes | The worker expires the session; the time is free; paying is no longer possible |
| 11 | Late payment | As 10, but pay in a second tab before the session is expired (or `stripe trigger checkout.session.completed` for an expired hold) | The payment is refunded in full and the return page says so |
| 12 | Declined card | Pay with `4000 0000 0000 0002` | Stripe refuses; nothing is booked once the session expires or is cancelled |
| 13 | Refunds | On the payment's page refund part, then the rest; try more than is left | Partly refunded, then Refunded; "more than is left" refused; refunds in the Stripe dashboard also appear after their webhook |

Record each run (date, Stripe API version, results) in `TEST_RESULTS.md`.

## 5. Automated tests

```bash
dotnet test --project tests/Booker.IntegrationTests --filter-class "Booker.IntegrationTests.StripeBillingTests"
dotnet test --project tests/Booker.IntegrationTests --filter-class "Booker.IntegrationTests.StripePaymentTests"
dotnet test --project tests/Booker.UnitTests        --filter-class "Booker.UnitTests.StripeUnitTests"
dotnet test --project tests/Booker.EndToEndTests    --filter-class "Booker.EndToEndTests.Phase10StripeTests"
dotnet test --project tests/Booker.IntegrationTests --filter-class "Booker.IntegrationTests.SmsCreditPurchaseTests"
dotnet test --project tests/Booker.IntegrationTests --filter-class "Booker.IntegrationTests.SmsWalletTests"
dotnet test --project tests/Booker.EndToEndTests    --filter-class "Booker.EndToEndTests.Phase11SmsCreditsTests"
```

## 6. SMS credits (Phase 11)

1. In test mode, create one product per package (for example "KeyBooker SMS credits, 250") with a **one-time**
   GBP price matching the seeded amount (`Sms50` £3.00, `Sms100` £5.50, `Sms250` £12.50, `Sms500` £22.50,
   `Sms1000` £40.00, `Sms2500` £87.50), and set `Sms__Prices__N__*` for each. A package without a price is shown
   but cannot be bought.
2. Add `checkout.session.expired`, `checkout.session.async_payment_succeeded`,
   `checkout.session.async_payment_failed` and `charge.refunded` to the platform endpoint's events (with
   `stripe listen`, all events are forwarded).
3. As an owner, open **SMS credits**, buy 250 with card `4242 4242 4242 4242`. Back on KeyBooker the page waits,
   then shows 250 credits once the webhook is processed. Check one `Purchase` entry in the history.
4. `stripe events resend <evt_id>` for the `checkout.session.completed` event: the balance stays 250.
5. Refund half the payment in the dashboard: 125 credits are removed. Refund the rest after using some credits:
   only what is left is removed, and `RefundShortfall` on the purchase shows the rest.
6. Start a purchase and abandon it; `stripe trigger checkout.session.expired` (or wait): the purchase shows
   "Not completed" and nothing is added.
7. Pay with a delayed method (for example a test SEPA debit in EUR, once EUR prices exist): credits arrive only on
   `async_payment_succeeded`.

## 7. Automatic SMS top-up (Phase 12)

1. Add `payment_intent.succeeded`, `payment_intent.payment_failed` and `payment_intent.canceled` to the platform
   endpoint's events (setup-mode sessions arrive as `checkout.session.completed`, already listed).
2. Switch on any SMS message kind, open **SMS messages**, choose **Save a card with Stripe** and use
   `4242 4242 4242 4242`. Back on KeyBooker the card shows as saved once the webhook is processed.
3. Set the level to 20, the package to 100 credits, a monthly limit of £10 and 2 top-ups per month, tick the
   authorisation and save. Bring the balance below 20 (or start with 0): within one worker pass (30 s) a payment
   intent appears in the dashboard; credits arrive only with `payment_intent.succeeded`, once (resend the event to
   check). An email confirms it if asked for.
4. Bring the balance below 20 again: the monthly limit (£10, one Sms100 is £5.50) allows one more; a third is not
   attempted this month.
5. Save card `4000 0000 0000 0341` (attaches, then declines) or `4000 0027 6000 3184` (needs authentication):
   the top-up fails, nothing is added, automatic top-up pauses and the owners get an email. Saving the settings
   again resumes it.

## 8. Twilio (Phase 12)

Set `Sms__Twilio__AccountSid`, `Sms__Twilio__AuthToken` and `Sms__Twilio__FromNumber` (or
`Sms__Twilio__MessagingServiceSid`) as environment secrets, and `Notifications__PublicBaseUrl` to the public address
Twilio can call back (for example an ngrok URL in development); status callbacks go to
`{PublicBaseUrl}/webhooks/sms/twilio` and are rejected unless Twilio's signature matches that exact URL. Twilio's
test credentials accept the magic numbers (`+15005550006` as sender); a trial account only sends to verified
numbers. `api.twilio.com` must be allowed by the network.
