# Deploying KeyBooker

_Phase 15. Production domain: https://www.keybooker.com_

Booker is one ASP.NET Core (.NET 10) process that hosts the web site and the background jobs, in front of one SQL
Server database. The hosting provider is not fixed (ARCHITECTURE §17): anything that runs a .NET 10 app behind an
HTTPS reverse proxy or load balancer works (Azure App Service, a container platform, or a Linux or Windows VM).

## 1. Environments

| Environment | Purpose | `ASPNETCORE_ENVIRONMENT` | Notes |
|---|---|---|---|
| Development | A developer's machine | `Development` | Fake email inbox at `/dev/mailbox`; no start-up checks; Stripe and Twilio optional |
| Staging | Rehearsal of each release | `Staging` | Same settings as Production, Stripe and Twilio in **test mode** |
| Production | www.keybooker.com | `Production` | Live keys; the start-up check refuses to run with an unsafe configuration |

Outside Development the application checks its configuration when it starts (§4) and stops with a list of what is
missing, rather than failing later in front of a customer.

## 2. What you need

* SQL Server 2022 or Azure SQL Database (compatibility level 160).
* A .NET 10 runtime host, behind HTTPS.
* An SMTP service for account emails (sign-in needs a confirmed email address).
* A certificate (PFX file or certificate store entry) to encrypt the sign-in key ring at rest, and a folder shared
  by every instance to keep it in.
* Stripe (live keys, two webhook endpoints) and Twilio, when billing and SMS are switched on.

## 3. Database

### 3.1 First deployment

1. Create an empty database, or let the migrator create it with `--create`.
2. Run the migrator with a **deployment** login (db_owner or equivalent). It applies everything in `/database`
   in order, records each script in `KB_SchemaVersions`, imports and publishes the templates, and re-applies the
   grants:

   ```bash
   dotnet run --project tools/Booker.DbMigrate -c Release -- --create --connection "<deployment connection string>"
   ```

   The connection string can also come from `BOOKER_DB_CONNECTION`.
3. Create the **application** login once per environment. It is only a member of `kb_app_executor`, which may only
   execute `KB_SP_` procedures and use `KB_TT_` table types: no table access, not db_owner (checked by
   `DatabaseSecurityTests`).

   ```bash
   sqlcmd -S <server> -d <database> -v AppLogin="booker_app" AppPassword="<strong password>" -i tools/create-app-login.sql
   ```

   In Azure SQL Database use a contained user or a managed identity added to `kb_app_executor` instead.
4. Make the first platform administrator (after they have registered and confirmed their email):

   ```bash
   dotnet run --project tools/Booker.DbMigrate -c Release -- --connection "<deployment connection string>" --grant-platform-admin owner@example.com
   ```

### 3.2 Every release

1. Back up the database (or take a point-in-time restore marker).
2. `--dry-run` lists the scripts that would run and changes nothing.
3. Run the migrator without options to apply them.
4. `--verify` checks that the database matches the release's `/database` folder; it exits **4** and prints
   `not verified` if any migration, procedure, function or seed script is missing or changed. Run it in the
   release pipeline after step 3 and stop the release if it fails.
5. Then deploy the application (§6).

Migrations only ever add or alter; procedures are re-created from their files on every release. The application
never changes the schema itself, at start-up or from a request (spec §43).

## 4. Configuration

Settings come from `appsettings.json`, `appsettings.Production.json` (committed, no secrets) and **environment
variables**, which win. Secrets are only ever set as environment variables or in the host's secret store, never
committed. A double underscore stands for `:` (`Email__Smtp__Host` is `Email:Smtp:Host`).

### 4.1 Required outside Development (the application will not start without them)

| Setting | Example | Why |
|---|---|---|
| `ConnectionStrings__Booker` | `Server=tcp:sql.example.net;Database=Booker;User ID=booker_app;Password=…;Encrypt=True` | The application login of §3.1 |
| `AppUrls__PublicBaseUrl` | `https://www.keybooker.com` | Links in emails and Stripe return addresses; must be https |
| `Email__Smtp__Host`, `Email__FromAddress` | `smtp.example.net`, `no-reply@keybooker.com` | Account confirmation and password reset |
| `DataProtection__CertificatePath` (+ `DataProtection__CertificatePassword`) or `DataProtection__CertificateThumbprint` | `/run/secrets/keyring.pfx` | Encrypts the key ring at rest (ADR-009) |
| `Stripe__PlatformWebhookSecret`, `Stripe__ConnectWebhookSecret` | `whsec_…` | Required as soon as `Stripe__SecretKey` is set |

### 4.2 Recommended (a warning is logged without them)

| Setting | Example | Notes |
|---|---|---|
| `DataProtection__KeyDirectory` | `/var/keybooker/keys` | A folder **shared by every instance and kept across restarts**; otherwise a new container or a second instance signs everyone out |
| `Email__Smtp__Port`, `__Security`, `__UserName`, `__Password`, `__TimeoutSeconds` | `587`, `StartTls` | `Security`: `StartTls` (default), `SslOnConnect`, `Auto`, `None` |
| `Email__FromName` | `KeyBooker` | |
| `Stripe__SecretKey` and the price settings | `sk_live_…` | Without it billing, deposits and SMS purchases are off. Price settings: STRIPE_TESTING §1 |
| `Sms__Twilio__AccountSid`, `__AuthToken`, `__FromNumber` or `__MessagingServiceSid` | | Without them no SMS is sent |
| `Notifications__PublicBaseUrl` | `https://www.keybooker.com` | Where Twilio sends status callbacks |
| `AllowedHosts` | `www.keybooker.com;keybooker.com` | Already set in `appsettings.Production.json` |

The start-up check also warns when the database login is `sa` or the connection trusts any server certificate.
Its messages name the setting and never repeat its value.

### 4.3 Behind a proxy or load balancer

TLS ends at the proxy, so the application must trust its `X-Forwarded-For` and `X-Forwarded-Proto` headers to
know the request was https (secure cookies, redirects, rate limiting by client address):

* `ForwardedHeaders__Enabled=true` (already in `appsettings.Production.json`).
* `ForwardedHeaders__KnownProxies__0=10.0.0.4` … to accept the headers only from your proxies. Without a list
  they are accepted from any address, which is only safe when the app cannot be reached except through the proxy.

HSTS and the https redirect are on outside Development.

### 4.4 Background jobs

The process runs the outbox, notification, SMS, Stripe and reconciliation workers. Every job claims its work in
SQL Server, so running them on several instances is safe, but for predictable load run them on one:

| Setting | Default | |
|---|---|---|
| `Booker__Jobs__Enabled` | `true` | Set `false` on every instance but one |
| `Booker__Jobs__ReconciliationIntervalMinutes` | `360` | Payment and SMS credit reconciliation (§7) |
| `Booker__Jobs__IntervalMinutes`, `…NotificationIntervalSeconds`, `…SmsIntervalSeconds`, `…StripeIntervalSeconds` | | Leave the defaults |

## 5. Stripe and Twilio

* Stripe: create the live products and prices (STRIPE_TESTING §2 shows the commands in test mode), then two
  webhook endpoints: `https://www.keybooker.com/webhooks/stripe/platform` (account events) and
  `https://www.keybooker.com/webhooks/stripe/connect` (connected-account events). Put each endpoint's signing
  secret in the settings of §4.1. Turn on the Customer Portal and Connect (Standard accounts).
* Twilio: set the settings of §4.2; status callbacks go to `{Notifications:PublicBaseUrl}/webhooks/sms/twilio` and are
  refused unless Twilio's signature matches.
* Staging uses Stripe and Twilio **test** credentials and goes through STRIPE_TESTING §4 to §8 before each
  release that touches payments or SMS.

## 6. Releasing the application

1. Build: `dotnet publish src/Booker.Web -c Release -o out`.
2. Apply and verify the database (§3.2).
3. Deploy `out/` with the settings of §4, `ASPNETCORE_ENVIRONMENT=Production`.
4. Point the host's probes at the health endpoints:

   | Endpoint | Meaning | Use |
   |---|---|---|
   | `/health/live` | The process is running | Liveness: restart when it fails |
   | `/health/ready` | The database answers (`KB_SP_Health_Check`) | Readiness: send traffic only when it is `Healthy` (503 otherwise) |

5. Check after each release:
   * `/health/ready` returns `Healthy`;
   * the home page, `/login` and one business's `/book/{slug}` load;
   * the log has no `Booker cannot start` error and no readiness warnings you did not expect;
   * `/admin/reconciliation` shows no issues;
   * `Booker.DbMigrate --verify` passed in the pipeline.

## 7. Monitoring

* Logs: the application logs through the standard .NET logging providers; send them to the host's log service.
  Passwords, tokens, card details and message text are never logged.
* Payment and SMS credit reconciliation runs every six hours and logs each problem at Critical level; alert on
  Critical. The same list is on `/admin/reconciliation` (ADR-102).
* Failed Stripe webhooks and failed notifications are on `/admin/logs` with a requeue button.

## 8. Rollback and recovery

* **Application:** redeploy the previous build. Migrations only add, so the previous build runs on the newer
  schema; procedures it calls keep their parameters or gain optional ones.
* **Database:** a migration that went wrong is fixed forward with a new migration. Restore from the backup of
  §3.2 only for data loss; then run `--verify` against the restored database and the matching release.
* **Key ring:** keep a copy of the certificate and of the key directory. Losing them signs everyone out and voids
  password-reset and confirmation links in flight; no business data is lost.
* **Stripe:** Stripe is the record of payments. After an outage, webhooks are retried by Stripe and the
  reconciliation page lists anything still out of step.
