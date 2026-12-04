# Solaris

Solaris is a CRM for a fictional US solar installer. It follows a customer from the quote request on the company's
website, through survey, design, permits, installation and inspection, to a running solar system, and then watches
that system's electricity production every day.

It has three parts:

- A marketing site with the quote form.
- A staff app for the office and its technicians.
- An API that also receives each system's readings, one every 15 minutes.

The work focuses on staying correct when things go wrong: a mail server that is down, an API that crashes, two
people changing the same record at once, devices that send the same readings twice, and dashboards over millions of
readings.

![The staff app's Production page: the fleet's last full day, its pace against the fleet median, a 30-day trend, the health of 150 systems and a map of the states](docs/images/production.png)

## Live demo

- **The marketing site and its quote form:** [solaris-clean.vercel.app](https://solaris-clean.vercel.app). The quote
  form sends a real welcome email to the address you type.
- **The staff app:** [solaris-crm.onrender.com/crm/](https://solaris-crm.onrender.com/crm/). Sign in as
  `demo.admin@example.com` (Admin) or `demo.technician@example.com` (Technician), same password for both `Testing27.`.

The data is invented, and anyone signed in can change it. A simulator sends each running system's readings every 15
minutes, so the dashboards always have a last day. It runs on free plans (Render for the API and the staff app, Aiven
for PostgreSQL, Vercel for the marketing site), so pages are slower than on a developer's machine.

## What it does

**For a visitor.** The quote form takes three steps (contact, property, last details) and, with an address service
key set, suggests complete US addresses as the visitor types. Sending it creates a lead and two emails: a welcome to the visitor and an alert to
the office. Sending it again, or fifty times at once, still makes one lead and two emails.

**For the office (Admin).**

- **Leads:** a list filtered by status, a lead's moves through its allowed statuses, and corrections to a typo in a
  name or an email. A contacted lead is converted into a customer and their first installation.
- **Installations:** each one moves through its stages in order, and only when the stage's condition is met: a
  completed survey before design, a recorded system size before permits, an assigned installer before installation,
  and so on. The page says what the next stage is waiting for, in the same words the API uses to refuse it. Every
  change is kept in the installation's history, and a change made on a page that is out of date is refused rather
  than saved over someone else's.
- **Technicians:** the Admin creates their accounts and assigns them to installations as surveyor, installer or
  inspector.
- **Production:** the fleet's last full day (what it made against what it should have, each system's health, those
  figures per state, and the systems that need a look), a 30-day trend, and each system's month and year.
- **Notifications:** emails that failed for good are listed and can be sent again.

**For a technician.** "My work" lists the installations they are assigned to, with the customer's details, and lets
them mark their own part complete.

**For a solar system.** When an installation is switched on, it gets a device key, shown once, and the customer gets
an email. The system's gateway uploads its readings in batches of up to 500, and a reading sent twice is stored once.
Readings up to 30 days late are accepted and correct the days they belong to.

<table>
  <tr>
    <td width="50%"><img alt="A system's month: each day's production against its target, and the running total" src="docs/images/system-month.png"></td>
    <td width="50%"><img alt="A system's year: every day's health as a calendar, and each month against its target" src="docs/images/system-year.png"></td>
  </tr>
  <tr>
    <td>A system's month: each day against its target, and the running total.</td>
    <td>A system's year: every day's health, and each month against its target.</td>
  </tr>
  <tr>
    <td width="50%"><img alt="An installation at Inspection: its stages, and why it can't be switched on yet" src="docs/images/installation.png"></td>
    <td width="50%"><img alt="The marketing site's quote form, first of three steps" src="docs/images/quote.png"></td>
  </tr>
  <tr>
    <td>An installation's stages, and what the next one is waiting for.</td>
    <td>The quote form on the marketing site.</td>
  </tr>
</table>

<sub>Screenshots from the demo data: invented customers and a year of simulated readings.</sub>

## How it's built

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/architecture-dark.png">
  <img alt="Solaris's architecture: the marketing site (on Vercel), the staff app and the inverter gateways reach one origin on a Render web service, where the API serves the staff app's files, /api and /health; its layers are WebAPI, Application, Domain and Infrastructure, with an outbox dispatcher and Hangfire's rollup job in the background; the API stores everything in PostgreSQL 18 on Aiven and sends email through Gmail's API over HTTPS." src="docs/images/architecture-light.png">
</picture>

The backend is a layered solution (`Domain` ← `Application` ← `Infrastructure` ← `WebAPI`, [ADR 1](docs/adr/0001-layered-solution.md)).
Some of the choices behind it:

- **The rules live in the Domain.** The lead and installation state machines, the stage conditions and production
  health are plain methods with unit tests covering every pair of statuses. The staff app never repeats a rule: it
  shows the actions and the reasons the API returns.
- **PostgreSQL does the integrity work.** Unique and partial indexes, `ON CONFLICT`, `FOR UPDATE SKIP LOCKED` and
  `xmin` hold the rules that application code can't hold on its own under concurrency
  ([ADR 12](docs/adr/0012-natural-keys-enforced-by-the-database.md), [ADR 13](docs/adr/0013-optimistic-concurrency-with-xmin.md)).
- **Closed by default.** Every endpoint needs a signed-in account unless it is on an explicit public list, and a test
  fails when a new endpoint is open without being on it ([ADR 9](docs/adr/0009-closed-by-default.md)). Staff sessions
  are a JWT in an HttpOnly cookie, with the staff app and the API on one origin
  ([ADR 7](docs/adr/0007-staff-sessions-in-a-cookie.md), [ADR 19](docs/adr/0019-one-origin-on-one-machine.md)).
- **Device keys** are a prefix and a hashed secret, one per running system, revoked when it is deactivated
  ([ADR 14](docs/adr/0014-device-keys.md)).
- **Each system's day is its own local day,** in its own time zone: a daylight-saving day has 92 or 100 readings, and
  the fleet's day is the last one that has ended everywhere, Hawaii included
  ([ADR 18](docs/adr/0018-local-time-per-installation.md)).
- **Health is judged against the fleet, not against a table alone.** A system's day is compared with how the whole
  fleet did that day against its own expectations (the fleet median), so a cloudy week doesn't make every system look
  broken ([ADR 15](docs/adr/0015-health-against-the-fleet.md)).

Every decision has a record with its options and trade-offs in [docs/adr](docs/adr/), and the full design is in
[architecture](docs/architecture.md).

## Built naive, measured, fixed

Four problems were each built the naive way first, measured, fixed, and measured again with the same script on the
same machine. The naive versions are tagged (`p1-before` … `p4-before`), and every figure here is recorded in
[measurements](docs/measurements.md) with its method and raw results.

| Problem | Measured | Before | After |
|---|---|---|---|
| [P1](#p1-the-quote-request-waited-for-email) The quote request waited for email | Response time, p95 | 4,031 ms | 23.6 ms |
| [P2](#p2-notifications-could-be-lost) Notifications could be lost | Emails lost in 9 fault runs | 1 | 0 |
| [P3a](#p3-duplicates-and-lost-updates) One form sent 50 times at once | Rounds with more than one lead | 20 of 20 | 0 of 20 |
| [P3b](#p3-duplicates-and-lost-updates) Two conflicting changes at once | Lost updates, 200 installations | 200 | 0 |
| [P4a](#p4-telemetry-at-volume) Devices uploading readings | Readings stored per second | 9,640 | 38,145 |
| [P4b](#p4-telemetry-at-volume) The fleet's dashboard over 11.4 million readings | Response time, p95 | 53,203 ms | 57.0 ms |

### P1: The quote request waited for email

**The problem.** The request sent both emails before answering, so the visitor waited for the mail server.

**The fix.** The lead and its two emails are saved in one transaction (a transactional outbox), and a dispatcher
sends them afterwards ([ADR 10](docs/adr/0010-transactional-outbox.md), [ADR 11](docs/adr/0011-outbox-dispatcher.md)).

**The result,** at 10 requests a second with the mail server simulated at 2 s an email
([§6](docs/measurements.md#6-p1--the-lead-request-waits-for-email), [results](perf/results/p1/)):

| | p50 | p95 | p99 | Errors |
|---|---|---|---|---|
| Before: emails sent in the request | 4,025.3 ms | 4,031 ms | 4,046.5 ms | 0 |
| After: transactional outbox | 19.5 ms | 23.6 ms | 26.6 ms | 0 |

**The trade-off.** The emails now wait in a queue instead of the visitor. At this load, their time to delivery was
p95 122,923 ms, set by how many are sent at once, which is a setting.

### P2: Notifications could be lost

**The problem.** The first design saved the lead, then queued its emails in a separate fire-and-forget Hangfire
call.

**The fix.** The same outbox as P1: a lead and its emails commit together, so a crash leaves both or neither.

**The result,** over three fault scenarios with three runs each
([§7](docs/measurements.md#7-p2--notifications-get-lost), [results](perf/results/p2/)):

| Scenario | Lost, before (3 runs) | Lost, after (3 runs) | Drain time, before → after |
|---|---|---|---|
| A 10-minute mail outage | 0 | 0 | 794 s → 299 s |
| A `kill -9` of the API | 1 (one run) | 0 | 301 s → 93 s |
| Both | 0 | 0 | 807 s → 119 s |

The one loss was a crash between saving a lead and queueing its alert, which nothing could retry.

**The trade-off.** Delivery is at least once: after a crash, an email can be sent twice, never zero times.

### P3: Duplicates and lost updates

**The problem.** The one-open-lead-per-email rule was a check-then-insert in the service, and installations had no
concurrency token, so the last change won.

**The fix.** A partial unique index enforces one open lead per email, and every installation change sends the
version it read (`xmin`, as `ETag` and back as `If-Match`).

**The result** ([§8](docs/measurements.md#8-p3--duplicates-and-lost-updates-under-concurrency), [results](perf/results/p3/)):

| P3a: the same quote form sent 50 times at once, 20 rounds | Rounds with more than one lead | Extra notifications |
|---|---|---|
| Before | 20 of 20 (up to 50 leads) | 1,950 |
| After | 0 of 20 | 0 |

| P3b: two conflicting changes at once, 200 installations | Lost updates | Invalid histories | 409 responses |
|---|---|---|---|
| Before | 200 | 199 | 0 |
| After | 0 | 0 | 200 |

**The trade-off.** The person whose change came second gets a 409 and has to reload the page, instead of silently
overwriting the first change.

### P4: Telemetry at volume

**The problem.** Readings were saved one by one with a check for each, and the dashboards added up raw readings on
every request.

**The fix.** A batch is one set-based `INSERT … ON CONFLICT DO NOTHING` on a real key, and a job keeps daily totals
and each date's fleet median up to date, recomputing only the days that changed
([ADR 16](docs/adr/0016-set-based-ingestion.md), [ADR 17](docs/adr/0017-incremental-daily-rollups.md)).

**The result** ([§9](docs/measurements.md#9-p4--telemetry-at-volume), [results](perf/results/p4/)):

| P4a: 1,000 devices backfilling 2 days, a fifth of the batches sent twice | Readings/s | Batch p95 | Duplicates stored |
|---|---|---|---|
| Before | 9,640 | 663 ms | 502 |
| After | 38,145 | 40 ms | 0 |

| P4b: 11.4 million readings, 10 requests a second | Before p50 | Before p95 | After p50 | After p95 | Target p95 |
|---|---|---|---|---|---|
| Fleet's day | 41,014 ms | 53,203 ms | 41.3 ms | 57.0 ms | < 100 ms |
| A system's month | 27.5 ms | 39.5 ms | 16.8 ms | 19.6 ms | < 50 ms |
| A system's year | 39.8 ms | 58.2 ms | 18.8 ms | 25.1 ms | < 50 ms |

Before, the fleet view kept up with about 4.5 of the 10 requests a second; after, with all 10. A regression is
recorded too: when each system's days began to be judged against the fleet, computing the median on every read put
the month at p95 93.3 ms and the year at 177.6 ms. Keeping each date's median in the rollup job brought them back to
the figures above.

**The trade-off.** The dashboards read totals the job keeps, so a new reading shows up after the job's next run,
which comes every minute, rather than at once.

## Tests

`dotnet test` in `backend/` runs the unit tests and the integration tests, which run on a real PostgreSQL 18 through
Testcontainers, each test with its own database. They include concurrency tests that release parallel requests at the
same moment (fifty identical quote forms, ten conflicting changes on one version, two rollup jobs or two dispatchers
at once), the guard test on public endpoints, and an architecture test on the layers. `npm test` in each frontend runs
its Vitest unit tests. What each level covers is in [testing](docs/testing.md).

## Running it locally

Prerequisites: the .NET 10 SDK, Node.js 22.13+, 24 or 26+, and Docker.

1. Copy the settings and fill in the database password, a JWT secret and the first Admin:
   ```sh
   cp .env.example .env
   ```
2. Start PostgreSQL 18 on `localhost:5433`:
   ```sh
   docker compose up -d
   ```
3. Start the API on `localhost:5228`. It applies the migrations and creates the first Admin at startup:
   ```sh
   cd backend/src/WebAPI && dotnet run --launch-profile http
   ```
4. Load the demo data (9 staff accounts, 241 leads, 191 installations, and a year of readings for 150 running
   systems), from the repository root:
   ```sh
   ConnectionStrings__Default="$(grep '^ConnectionStrings__Default=' .env | cut -d= -f2- | tr -d '"')" \
     dotnet run --project backend/tools/Solaris.Demo -- seed --Demo:Password='<a password>'
   ```
   To keep new readings coming, run the simulator beside the API:
   `dotnet run --project backend/tools/Solaris.Demo -- simulate --Demo:ApiUrl=http://localhost:5228`.
5. Start the staff app on `localhost:5174/crm/` and the marketing site on `localhost:5173`:
   ```sh
   cd frontend/staff && npm install && npm run dev
   cd frontend/marketing && npm install && npm run dev
   ```
6. Sign in to the staff app as the first Admin from `.env`, or as `demo.admin@example.com` or
   `demo.technician@example.com` with the password given to the seed.

Every setting, the Docker images and the deployment are in [operations](docs/operations.md).

**Reproducing a measurement:** check out the tag for the before (`git switch --detach p4-before`) or `main` for the
after, then run the problem's script, for example `perf/p4/run.sh b 1 after`. Each script starts its own database
and API; the method, the conditions and each script's options are in [measurements](docs/measurements.md).

## What v1 doesn't do

- Proposals, pricing, contracts, payments and invoices.
- Documents and file uploads; each stage records its status only.
- A customer portal, mobile apps or SMS.
- Weather data. Expected production uses fixed monthly sun hours per state, and health is judged against the fleet
  median for the day instead. That median is national, so a storm over one region can flag that region's healthy
  systems for the day.
- More than one company.

The full list, with the reasons, is in [functional requirements](docs/functional-requirements.md#out-of-scope-for-v1).

## Stack

ASP.NET Core (.NET 10) · EF Core · PostgreSQL 18 · Hangfire · MimeKit · React · TypeScript · Vite ·
Tailwind CSS · TanStack Query · React Hook Form · Zod · Docker Compose · Caddy · Render · Aiven · Vercel · xUnit · Testcontainers · Vitest · k6

## Documentation

- [Domain](docs/domain.md): the business, its vocabulary, the people involved and the customer journey
- [Functional requirements](docs/functional-requirements.md): what the system must do, and its business rules
- [Non-functional requirements](docs/non-functional-requirements.md): the scale and the quality targets
- [Architecture](docs/architecture.md): how the system is built
- [Architecture decisions](docs/adr/): one record per decision, with its options and trade-offs
- [Testing](docs/testing.md): what is tested, at which level, and how
- [Operations](docs/operations.md): configuration, running, CI and deployment
- [Measurements](docs/measurements.md): the four measured problems, their method and their results

## License

[MIT](LICENSE)
