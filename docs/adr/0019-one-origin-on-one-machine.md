# 19. The staff app and the API on one origin, on one machine

**Status:** Accepted · **Last changed:** 2026-11-28

**Context:** The site is a demonstration, hosted at no cost. The staff app's session is a `SameSite=Strict` cookie on
`/api`, and requests that change data must come from the API's own origin (ADR 7), so the staff app and the API
must share one host name. The API also runs background work all day: the outbox dispatcher and Hangfire poll the
database every few seconds, and the rollup job runs every minute.

## Options
- **A.** One always-on Linux machine running Docker Compose: Caddy in front (TLS, the staff app's files, and a reverse
  proxy to the API on the same host name), the API and PostgreSQL behind it. The marketing site hosted on its own.
- **B.** A platform that sleeps when idle for the API, with a separate hosted PostgreSQL (one that scales to zero).
- **C.** A managed platform's always-on API and database, paid.

## Decision
**A.** The machine is a free virtual machine (Arm, Ubuntu). Caddy is the only service with published ports and
the only proxy the API believes for the client's address (`ForwardedHeaders__KnownNetworks`, one fixed address on a
pinned subnet). The database sits on an internal network with the API alone. The API applies its migrations at
startup (`Database__MigrateOnStartup`), which a single instance allows. The staff app is served under `/crm/`; the
marketing site sends the quote form across sites, through CORS (BR-S2).

## Trade-offs
- The machine is ours to run: operating-system updates, the firewall, disk space and backups.
- One machine is one point of failure; the marketing site, hosted elsewhere, stays up when it is down.
- One API instance: the rate limits' counts in memory and the startup migrations depend on it. A second instance
  would need a shared limit store and migrations applied before the release.
- A free machine's terms can change; the compose file and the image run on any Linux host with Docker.

## Alternative that could also work
**B**, a sleeping web service with a hosted PostgreSQL. It costs nothing and needs no server to look after, but the
first visit after a quiet spell waits for the service to wake, background work stops while it sleeps, and a
database that bills by active time is kept awake by the polling. The staff app would still need to share the
API's host name, served by the API itself or through a proxy.
