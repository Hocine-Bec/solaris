# 19. The staff app and the API on one origin, in one free service

**Status:** Accepted · **Last changed:** 2026-12-04

**Context:** The site is a demonstration, hosted at no cost. The staff app's session is a `SameSite=Strict` cookie on
`/api`, and requests that change data must come from the API's own origin (ADR 7), so the staff app and the API
must share one host name. The API also runs background work all day: the outbox dispatcher and Hangfire poll the
database every few seconds, and the rollup job runs every minute.

## Options
- **A.** One always-on Linux machine running Docker Compose: Caddy in front (TLS, the staff app's files, and a reverse
  proxy to the API on the same host name), the API and PostgreSQL behind it. The marketing site hosted on its own.
- **B.** A free web service that sleeps when idle, running the API, which serves the staff app's files itself, with a
  free hosted PostgreSQL; kept awake by an uptime monitor's requests.
- **C.** A managed platform's always-on API and database, paid.

## Decision
**B**: one Render web service and Aiven's PostgreSQL. The free machines of A need a payment card the project
couldn't use. The service runs one container (`deploy/render/Dockerfile`): the API serves the staff app under `/crm/`
(`StaffApp__Root`) with the headers and caching Caddy gave it, and the readings simulator runs beside it. An uptime
monitor requests `/health/ready` every 5 minutes, so the service never sleeps and the background work keeps running.
Emails go through Gmail's API over HTTPS, as the free plan blocks the SMTP ports. The API applies its migrations at
startup (`Database__MigrateOnStartup`), which a single instance allows. The marketing site sends the quote form
across sites, through CORS (BR-S2).

## Trade-offs
- Small and shared: the service's CPU and memory are a fraction of a machine's, and the database is another
  provider's, reached over the internet, so pages are slower than on a developer's machine.
- Free plans' terms: the service is free for one always-on instance a month, the database holds 1 GB and a capped
  number of connections (a small pool and few Hangfire workers), and either provider can change its plan.
- Nothing on the service's disk survives a restart: the simulator's progress is lost, so it goes back 29 days each
  time and relies on duplicates being stored once (BR-T1).
- One API instance: the rate limits' counts in memory and the startup migrations depend on it. A second instance
  would need a shared limit store and migrations applied before the release.
- Two processes in one container, under a shell script; the image isn't the chiseled one the API uses elsewhere.

## Alternative that could also work
**A**, one machine under Docker Compose (`deploy/compose.yaml`, kept and documented in operations.md). It never
sleeps, has room to spare and keeps the database beside the API, but the machine is ours to run (updates, the
firewall, backups), and the free ones need a payment card.
