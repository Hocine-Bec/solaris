# Operations

How Solaris is configured, run, observed, built and deployed.

**Status:** built: typed configuration, the local database in docker compose, migrations at startup when the settings
ask (on in Development), the email provider switch (the Gmail settings are required only when Gmail sends), the
notifications mode, the health checks and logging, the API's Docker image, the deployed site's compose stack and its
demo data.

---

## Configuration

Standard ASP.NET Core configuration, from two places:

- **`backend/src/WebAPI/appsettings.json`** (committed): non-secret defaults only, such as the JWT issuer and the
  sender's name.
- **Environment variables**, which override it using `Section__Key` names: the secrets, and anything specific to
  one machine. Locally they come from one gitignored `.env` file at the repository root (copy `.env.example`),
  which the IDE and docker compose load; in production, the hosting platform sets them. The API never reads a
  `.env` file itself.

Each section binds to a typed options class, validated as soon as the API is built: a missing or invalid setting
stops it before it touches the database, and the error names every setting at fault. Code never reads environment
variables directly, and secrets never go in `appsettings.json`.

| Key | Where | Values / notes |
|---|---|---|
| `ConnectionStrings__Default` | `.env` | PostgreSQL connection string, as `Key=Value` pairs (`Host=…;Port=…;Database=…;Username=…;Password=…`). A `postgres://` address, as hosted databases show it, stops the API at startup with a message that names the setting and doesn't print it |
| `Jwt__Secret` | `.env` | The token signing key, at least 32 characters |
| `Jwt__Issuer`, `Jwt__Audience` | `appsettings.json` | `solaris-api`, `solaris-staff` |
| `Jwt__LifetimeHours` | `appsettings.json` (`8`) | How long a staff session lasts, 1 to 24 hours |
| `Admin__Name`, `Admin__Email`, `Admin__Password` | `.env` | The first Admin account, created at startup when no active Admin exists; the API stops if there is neither. All three or none; the password follows the password rule ([architecture](architecture.md#9-security)). Once an Admin exists they can be removed |
| `Cors__AllowedOrigins__0`, `__1`, … | `appsettings.Development.json` (`http://localhost:5173`) | The sites whose pages may send the quote form, as origins (`https://www.example.com`: scheme, host, optional port, no path). Empty outside Development: no other site may call the API. Any other endpoint answers no other site; the staff app needs none ([architecture](architecture.md#9-security)) |
| `Notifications__Mode` | `appsettings.json` (`Outbox`) | `Outbox`: the request saves a new lead's two emails as outbox messages, with the lead, and the outbox dispatcher sends them in the background ([architecture](architecture.md#6-notifications)). `Synchronous`: the request sends them itself before it answers, and writes no outbox messages; Development only, for measurements, and the API refuses it elsewhere |
| `Outbox__MaxConcurrentSends` | — | How many of a batch's emails the dispatcher sends at once, 1 to 20; 5 by default (Gmail refused emails from one account at about 10 at once). The P1 and P2 measurement runs set 20, as many as the Hangfire reference's workers |
| `Email__Provider` | `appsettings.json` (`Gmail`), `appsettings.Development.json` (`Recording`) | `Gmail` sends real email; `Recording` sends nothing, and the API refuses it in Production |
| `Email__FromName` | `appsettings.json` | The sender name shown on emails: `Solaris` |
| `Email__FromAddress` | `.env` | The sender's address; sales notifications are sent to it too |
| `Email__SiteUrl` | `appsettings.Development.json` (`http://localhost:5173`); the environment outside Development | The marketing site's address, for the links in emails (the welcome email links to its How it works page); required, absolute |
| `Email__SimulatedLatencyMs` | `appsettings.json` | `Recording` only: how long each email takes, 2000 ms by default |
| `Email__Gmail__ClientId`, `Email__Gmail__ClientSecret`, `Email__Gmail__RefreshToken` | `.env` | Required only when `Email__Provider=Gmail`. The emails go through Gmail's API over HTTPS (`users.messages.send`), so no SMTP port is needed: the Google Cloud project needs the Gmail API enabled, and the refresh token the `https://mail.google.com/` scope |
| `Jobs__WorkerCount` | — | How many background jobs Hangfire runs at once, 1 to 20; unset, Hangfire's default (five per processor, at most 20). Each running job holds a database connection, so a database with few connections needs fewer ([Render](#deployment-on-render)) |
| `StaffApp__Root` | the Render image (`/app/crm`) | The staff app's build folder, when the API serves the app itself under `/crm/`; it must hold the app's `index.html`, or the API stops at startup. Unset by default: Vite serves the app locally and Caddy in the compose deploy |
| `FaultInjection__Enabled` | — | Development only (the measurement harness): `true` starts the API with the email fault on; `false` by default |
| `RateLimiting__Enabled` | — | `true` by default: 5 quote forms and 10 password checks per minute per client address ([architecture](architecture.md#9-security)). `false` only in Development, for measurement runs (the scripts in `perf/` set it); the API refuses it elsewhere |
| `ForwardedHeaders__KnownNetworks__0`, `__1`, … | — | The proxies whose `X-Forwarded-For` and `X-Forwarded-Proto` the API believes, as networks (`10.0.0.0/8`, or `10.1.2.3/32` for one address). Empty by default: no forwarded header is believed, and the rate limits count the connection's address. Set where the API runs behind a proxy, once its addresses are known; an entry that isn't a network stops the API at startup |
| `Database__MigrateOnStartup` | `appsettings.Development.json` (`true`); `deploy/compose.yaml` and Render (`true`) | Applies the pending migrations at startup, before the first Admin is checked and anything is served. `false` by default: elsewhere the migrations are applied on purpose ([migrations](#database-migrations)) |
| `POSTGRES_PASSWORD` | `.env` | Not read by the API: docker compose gives it to the local database ([running locally](#running-locally)) |

---

## Running locally

Prerequisites: the .NET 10 SDK and Docker. Copy `.env.example` to `.env` at the repository root and fill it in. On
a database with no Admin yet, the `Admin__…` settings are required: the API creates the first Admin from them, and
stops if they are missing.

- **The database:** `docker compose up -d` at the repository root starts PostgreSQL 18, with the password from
  `.env` (`POSTGRES_PASSWORD`, which the connection string repeats). It listens on `localhost:5433`, for this
  machine only, so it never collides with another PostgreSQL on 5432. It restarts with Docker, and its data stays in
  the `postgres-data` volume until `docker compose down -v`. Any PostgreSQL client connects with the same host, port,
  user (`postgres`) and password.
- **The API from VS Code:** a launch configuration with `"envFile"` pointing at the repository's `.env` loads it
  into the API's environment.
- **The API from a terminal:** load the file into the shell, then run the API from its folder:

  ```sh
  set -a; . ./.env; set +a          # at the repository root
  cd backend/src/WebAPI && dotnet run
  ```

- **The API in a container:** `docker compose --profile api up -d --build` builds the image
  ([Build and CI](#build-and-ci)) and starts it next to the database, once the database answers its health check.
  It reads the same `.env`, reaches the database by its compose name (`postgres:5432`), and answers on
  `localhost:5229`, so it never collides with the API run on the host (5228). It runs in Development, which applies
  the migrations at startup; without the profile, `docker compose up -d` still starts only the database.
- **The frontends** (Node.js 22.13+, 24 or 26+): `npm install`, then `npm run dev`, in each app's folder.
  - `frontend/marketing/`, on `http://localhost:5173`, calls the API at its `VITE_API_BASE_URL`
    ([configuration](../frontend/marketing/README.md#configuration)).
  - `frontend/staff/`, on `http://localhost:5174/crm/` (the path it is deployed under), calls `/api` on its own
    address; its development server passes those requests to the API on `http://localhost:5228`
    (`API_PROXY_TARGET` changes it, [configuration](../frontend/staff/README.md#configuration)).

In Development, the API sends no real email: `Email__Provider` is `Recording`, so the Gmail settings can stay out
of `.env`. To send real emails locally, set `Email__Provider=Gmail` with the three Gmail secrets. Development also
runs the measurement harness ([measurements](measurements.md#4-measurement-harness)).

In Development, the API reference (Scalar) is served under `/scalar`, from the OpenAPI document at
`/openapi/v1.json`. The API seeds nothing itself. A local database gets data from the demo tool, the same as the
deployed site's ([demo data](#demo-data)), or, for the measurements, from the dataset generator
([measurements](measurements.md)):

```sh
ConnectionStrings__Default="$(grep '^ConnectionStrings__Default=' .env | cut -d= -f2- | tr -d '"')" \
  dotnet run --project backend/tools/Solaris.Demo -- seed --Demo:Password='<a password>'
```

The seed writes the past only. To keep the days coming, run the simulator beside the API (it keeps going every 15
minutes; `--Demo:Once=true` sends one round and stops):

```sh
dotnet run --project backend/tools/Solaris.Demo -- simulate --Demo:ApiUrl=http://localhost:5228
```

---

## Database migrations

EF Core migrations live in `Infrastructure`. They are applied at startup when `Database__MigrateOnStartup=true`: in
Development, and on the deployed site, where one API instance runs, so no two instances migrate at once. A migration
that fails stops the API before it serves anything. With several instances, apply them as a step before the
release instead (`dotnet ef database update` below, or a migration bundle).

The EF Core tools build the model through a design-time factory (`DesignTimeDbContextFactory`), so they don't need
the API's settings. They need the API as the startup project, since it references `Microsoft.EntityFrameworkCore.Design`.
Commands that reach a database take the connection string explicitly:

```sh
dotnet ef database update --project backend/src/Infrastructure --startup-project backend/src/WebAPI \
  --connection "Host=…;Database=…;Username=…;Password=…"
```

---

## Health and logging

- **Health checks:** `/health/live` and `/health/ready`, for `GET` and `HEAD` (uptime monitors often ask with `HEAD`),
  open to anyone. The body is only the status,
  `Healthy` or `Unhealthy`; why a check failed goes to the log, at Error.
  - `/health/live` answers `200` while the process is up. It runs no check, so a database outage doesn't get the API
    restarted: a restart wouldn't bring the database back.
  - `/health/ready` answers `200` when the database answers a `SELECT 1`, and `503` when it doesn't. The check uses a
    connection of its own, outside the API's pool, with 2 seconds to connect and 2 for the answer, and drops the
    connection on a timeout instead of asking the server to cancel: a database that hangs gets a `503` in about 2 to
    4 seconds, and holds none of the pool's connections. The mail server isn't checked: the outbox keeps a new
    lead's emails until it is back (BR-N1), so an outage there doesn't stop the API.
  - A health request that succeeded is logged at Verbose, so a platform's probe doesn't fill the log; a failed one is
    logged like any other request.
- **Logging:** Serilog structured logs, including a line for every request (method, path, status, elapsed time), written
  to the console, and in Development also to daily-rolling files (`logs/` in the API's folder, 7 days kept). Outside
  Development the console is the only output: the hosting platform keeps it, and a container's files go with it. Every line written during a request ends with its trace id, which is
  the middle part of an error response's `traceId` (`00-<trace id>-…`), so a 500 leads to its exception. EF Core's
  own failure events (a failed command, save, query or connection) are logged at Debug: the code that catches the
  exception decides whether it is an error, so an expected duplicate logs nothing and a bug is logged once.
  ASP.NET Core and EF Core log at Warning and above only (`Serilog:MinimumLevel:Override` in `appsettings.json`): the
  request line above replaces ASP.NET Core's own, and SQL isn't logged, the outbox dispatcher's check every 2 s
  included. To see the SQL, set `Serilog__MinimumLevel__Override__Microsoft.EntityFrameworkCore.Database.Command` to
  `Information`; shells can't assign a name with dots, so through `env`, for example
  `env 'Serilog__MinimumLevel__Override__Microsoft.EntityFrameworkCore.Database.Command=Information' dotnet run`.
  Performance numbers come from the load tool, not from logs ([measurements](measurements.md)).

---

## Build and CI

- **Docker image:** [`backend/Dockerfile`](../backend/Dockerfile), built from the repository root
  (`docker build -f backend/Dockerfile -t solaris-api .`). The build stage restores on `dotnet/sdk:10.0` before
  copying the sources, so the packages stay cached, and publishes the API in Release. The image runs on
  `dotnet/aspnet:10.0-noble-chiseled-extra`: Ubuntu chiseled, with no shell or package manager, as its non-root
  user, the app's files owned by root; "extra" adds the time-zone data the local days need (BR-P4). It listens on
  8080 over plain HTTP, TLS ending at the platform's edge, and has no `HEALTHCHECK` (there is no shell or curl in
  it): the platform probes `/health/ready` from outside. `.dockerignore` lets in only `global.json` and the sources
  the images are made from (the backend, the demo tool, the staff app and the brand), without installed packages or
  build output, so no `.env` reaches an image.
- **The Render image:** [`deploy/render/Dockerfile`](../deploy/render/Dockerfile), from the repository root
  (`docker build -f deploy/render/Dockerfile -t solaris-render .`): the staff app built on `node:26-alpine`, the API
  and the demo tool published on `dotnet/sdk:10.0`, run on `dotnet/aspnet:10.0-noble` (Ubuntu with a shell, for its
  start script's two processes), as the non-root user ([Render](#deployment-on-render)).
- **The demo tool's image:** [`backend/tools/Solaris.Demo/Dockerfile`](../backend/tools/Solaris.Demo/Dockerfile),
  built the same way from the same base images, with its own ignore file beside it (only the sources it is made from).
  Its `/demo` folder belongs to the app user, so the volume mounted there takes that owner ([demo data](#demo-data)).
- **CI:** GitHub Actions ([`.github/workflows/ci.yml`](../.github/workflows/ci.yml)), on every pull request and on
  `main` after each merge, on GitHub's hosted Ubuntu runners. Four jobs run side by side:
  - **API:** .NET 10 → restore → build (warnings are errors) → unit and integration tests. Testcontainers starts
    PostgreSQL 18 in the runner's Docker.
  - **Marketing site** and **Staff app:** Node.js 26 → `npm ci` → lint → tests → build.
  - **Docker images:** `docker build -f backend/Dockerfile -t solaris-api .`, then the demo tool's and the Render
    image, pushed nowhere, so
    a Dockerfile that no longer builds fails the pull request. There is no layer cache: the base images come from Microsoft's registry on
    every run.

  The actions are pinned to a commit, with their release in a comment. The workflow can only read the repository.
  A newer push to the same branch cancels the run it replaces.

---

## Deployment on Render

The site runs as one free Render web service, with its database on Aiven's free PostgreSQL plan
([ADR 19](adr/0019-one-origin-on-one-machine.md)). The marketing site is hosted on its own (Vercel).

- **One container** (`deploy/render/Dockerfile`, built by Render from the repository): the API, which serves the
  staff app's files itself under `/crm/` (`StaffApp__Root`), so the app and the API share Render's host name and the
  session cookie and the same-origin check work unchanged (ADR 7). `/` and `/crm` redirect to `/crm/`; the app's
  built assets are cached for a year (Vite names them after their content), everything else is checked on each visit;
  only the app's files are compressed. Every answer carries `X-Content-Type-Options`, `X-Frame-Options` and
  `Referrer-Policy`, and HSTS on HTTPS.
- **The simulator beside it:** `deploy/render/start.sh` starts it in the background when the devices file is there
  (`/etc/secrets/demo-devices.csv`, a Render secret file), restarting it a minute after it stops, then runs the API in
  its own place. The simulator waits until the API answers `/health/live`, then sends to `http://localhost:8080`. Render's disk doesn't survive a restart, so its
  progress file (`/tmp`) is lost: it then goes back 29 days, and what was already sent counts as duplicates.
- **Email:** Gmail's API over HTTPS. Render's free services can't open the SMTP ports (25, 465, 587).
- **Kept awake:** a free service sleeps after 15 minutes without requests; an uptime monitor requests
  `/health/ready` every 5 minutes, which also keeps Hangfire, the outbox and the simulator running, and alerts when
  the API or its database is down.
- **The database:** Aiven's free plan (1 CPU, 1 GB memory, 1 GB of disk, a capped number of connections). The
  connection string carries `SSL Mode=VerifyFull` with Aiven's CA certificate (a Render secret file) and a
  `Maximum Pool Size` under the plan's connections, and `Jobs__WorkerCount` keeps Hangfire's share small.
- **Settings:** in Render's environment: the connection string, `Jwt__Secret`, the first Admin, the Gmail sender,
  `Email__SiteUrl` and `Cors__AllowedOrigins__0` (the marketing site), `Database__MigrateOnStartup=true`,
  `Jobs__WorkerCount`, and `ForwardedHeaders__KnownNetworks__0` (Render's proxy).
- **Not exposed:** the API reference (Scalar), the OpenAPI document and the Hangfire dashboard exist only in
  Development.
- **Release:** a merge to `main` rebuilds the image and replaces the running one; the first start creates the schema
  and the first Admin. The demo data is seeded once from a developer's machine against the database
  ([demo data](#demo-data), `dotnet run` against Aiven's connection string), and its devices file uploaded as the
  secret file.

## Deployment on one machine (compose)

The same site can run on one Linux machine under Docker Compose (`deploy/compose.yaml`), with Caddy in front:

| Service | Image | What it does |
|---|---|---|
| `caddy` | `caddy:2` | The only service with published ports (80, 443). Ends TLS with a certificate it gets and renews itself, redirects HTTP to HTTPS, and serves one origin: `/api/*` and `/health/*` go to the API, `/crm/` serves the staff app's build (`deploy/Caddyfile`) |
| `api` | `solaris-api`, built from `backend/Dockerfile` | Production, migrating at startup; reached only through Caddy |
| `postgres` | `postgres:18` | On an internal network with the API alone; its data in a named volume |

- **One origin:** the staff app and the API share Caddy's host name, so the session cookie (`SameSite=Strict`,
  `Path=/api`) and the same-origin check work unchanged. Caddy passes the `Host` header on as it came. The staff app
  is built for `/crm/` (`base` in its `vite.config.ts`, the router's `basename`). The marketing site is hosted on
  its own and sends the quote form across sites: its origin goes in `Cors__AllowedOrigins__0`, its address in
  `Email__SiteUrl`, and it's built with `VITE_API_BASE_URL=https://<host>/api`.
- **The client's address:** the `edge` network's subnet is pinned (`172.30.0.0/24`) and Caddy has a fixed address in
  it, `172.30.0.10`, the only entry in `ForwardedHeaders__KnownNetworks`. Caddy replaces the client's own
  `X-Forwarded-*` headers with its own, so the rate limits count the real client; any other sender's headers are
  ignored.
- **Settings:** `deploy/.env` (from `deploy/.env.example`, gitignored): the host name, the database password, the
  JWT secret, the first Admin, the Gmail sender and its OAuth client, and the marketing site's address. Production
  refuses the `Recording` sender, so the Gmail settings are required.
- **Not exposed:** the API reference (Scalar), the OpenAPI document and the Hangfire dashboard exist only in
  Development, so the deployed site answers 404 for them.
- **Data protection keys:** not persisted. The session is a JWT signed with `Jwt__Secret`, and nothing in the API
  uses ASP.NET Core data protection, so the startup warning that the keys live in the container and aren't encrypted
  changes nothing: a redeploy signs nobody out.
- **Release:** the staff app is built (`npm run build` in `frontend/staff`) and its `dist` copied to `deploy/crm/`;
  then `docker compose -f deploy/compose.yaml up -d --build` builds the API's image on the machine and replaces
  what changed. The first start creates the schema and the first Admin.

### Demo data

The deployed site is a demonstration, so its database holds invented data (`backend/tools/Solaris.Demo`), seeded once
after the first start, when the API has created the schema and the first Admin:

```sh
docker compose -f deploy/compose.yaml run --rm demo
```

- **What it makes:** 9 staff accounts (2 Admins, 6 technicians, 1 deactivated), 241 leads at every status, 190
  customers (one returning, with a second installation), and 191 installations across the whole pipeline: 6 at each
  stage, 6 cancelled with a reason, 4 deactivated, and 150 Active in 32 states, switched on over the past year, half
  of them in the sunniest cities. Each installation
  goes through the Domain's own methods (its stages and their conditions, assignments and completions, its history),
  dated in the past, so it holds only what the rules allow. The two failed welcome emails are the outbox's only
  rows; nothing is sent.
- **Production history:** each system's readings from its switch-on, every quarter hour (`COPY`), and every day
  marked for the rollup job. Measured on a seed (2026-11-29, a throwaway database, the tool run with `dotnet run`):
  2,760,659 readings in 15.2 s, `energy_readings` 231,202,816 bytes (`pg_total_relation_size`), the database
  243,737,103 bytes (`pg_database_size`); the rollup job had added up its 28,916 days within about 10 s. About the same
  on any day, as every date is counted back from the seed. Most systems are healthy, nine degraded, four failing, and
  two stopped reporting (three and nine days before the seed), so the fleet's view shows every health. The weather is
  the country's for the day times its region's: a cloudy day moves everyone, and now and then one region has clouds of
  its own, which pulls its systems behind the fleet's middle for that day.
- **Accounts:** `demo.admin@example.com` (Admin) and `demo.technician@example.com` (Technician), and the others,
  sign in with `Demo__Password` (`deploy/.env`), meant to be shown on the site. Anyone with it can change the demo's
  records. Every address is at example.com and every phone number in 555-0100 to 555-0199, so nothing reaches a real
  person.
- **Only once:** it refuses a database that is missing a migration, or that holds any lead, customer, installation,
  reading, notification or staff account beyond the first Admin; the check and the writes are one transaction,
  under an advisory lock, so two runs can't both seed.
- **Device keys:** the Active systems' keys go to `/demo/devices.csv` in the `demo-devices` volume, readable by the
  tool's user only, for the readings simulator; the database keeps only their hashes (ADR 14).

The seed writes the past; the **simulator** keeps the systems sending, so the dashboards always have a last day:

```sh
docker compose -f deploy/compose.yaml --profile demo up -d simulator
```

- **What it sends:** a minute after every quarter hour, each Active system's readings since the last round, with its
  own key, to `POST /api/telemetry/readings` on the internal network, in batches of up to 500, as a gateway would.
  The readings come from the same model as the seed's, so they continue its history. The two silent systems send
  nothing; a system whose key a visitor replaced, or that a visitor switched off, is named in the log and skipped.
  When every key is refused, the keys file belongs to another seed: the round says so and isn't saved as sent, so
  the gap is filled once the right file is back.
- **Where it resumes:** how far it has sent is kept in `/demo/devices.csv.sent`. A stop, a restart or an API that
  doesn't answer leaves a gap that the next round fills, up to 29 days back (the API takes 30). A round that fails is
  sent again whole: readings already stored are counted as duplicates (BR-T1). With no progress file (its first run,
  or on Render after a restart), it goes back the full 29 days, which meets the seeded history.
- **Its log:** one line a round (`docker compose -f deploy/compose.yaml logs simulator`): the systems, the readings
  stored, those already there, and any refused.
- **After a new seed** (a new database, so new keys), restart it, so it reads the new keys. What it had sent before is
  older than the new seed, so its first round only finds readings already there.
