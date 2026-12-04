# Solaris staff app

The app [Solaris](../../README.md)'s staff work in: the office (Admin) runs leads, customers, installations,
production, failed notifications and accounts; technicians see the installations they're assigned to.

**Status:** signing in, the app's frame, the Leads, Customers, Installations and Production screens, My work, the Users screens and
Notifications are built: the session, the navigation by role, the account menu, the themes, the states every screen shares, the
client that talks to the API, the leads and their conversion, the customers, the installations, the fleet's production and each
system's, a technician's own work, the staff accounts, and the emails still being tried or failed.

## Pages

| Route | Page |
|---|---|
| `/login` | Signing in (`?returnTo=` remembers the page to come back to) |
| `/` | Opens the account's landing page: Leads for the office, My work for technicians |
| `/leads`, `/customers`, `/installations`, `/production`, `/notifications`, `/users` | The office's six sections, in the side bar; a technician who opens one sees Not allowed |
| `/leads`, `/leads/:id` | The leads, and one lead with its moves (see Leads and customers below) |
| `/customers`, `/customers/:id` | The customers, and one customer with their installations |
| `/installations`, `/installations/:id` | The installations, and one installation (see Installations below); `?month=2026-11` or `?year=2026` opens its Production tab on that period |
| `/production` | The fleet's day (see Production below) |
| `/users`, `/users/:id` | The staff accounts, and one account (see Users below) |
| `/notifications` | The emails still being tried, and those that failed for good, with retrying them (see Notifications below) |
| `/my-work`, `/my-work/:id` | A technician's work, and one installation they're assigned to (see My work below); an Admin who opens it sees Not allowed |
| Any other | Page not found, inside the frame |

Every page but `/login` needs a session: without one, the sign-in page opens and remembers the address.

## Signing in

- **The page:** one card, in the chosen theme. The form checks that both fields are filled and the email looks like
  one; the API answers the rest. Every refusal shows one message, "The email or password is incorrect.", as the API
  answers the same way for an unknown email, a wrong password or a deactivated account. After a refusal the email
  stays, the password is cleared and hidden, and focus moves to it.
- **Beside it, on large screens** (1024 px wide and more, in landscape): the house from the home page's How it works,
  drawing itself through the six steps, about 20 seconds a round, with the step names below it. At switch-on the sun
  rises beside the roof, its light reaches the panels, they light up in a wave from its side, then the windows glow;
  while the house holds, the sun gives off slow rings. The drawing is decoration (`aria-hidden`); with the system's
  reduced-motion setting it shows the switched-on house, still. Below that size, the card alone.
- **The password field:** paste works, so password managers do (the fields say `autocomplete="username"` and
  `"current-password"`); a button shows the password; a warning appears when Caps Lock is on.
- **Where it leads:** back to the page the session ended on, if it is an address inside the app that the account's
  role sees (a page left by one person never opens for the next); otherwise the account's landing page. Opening the
  sign-in page while signed in goes straight there.
- **The session:** the API keeps it in an HttpOnly cookie for eight hours; the app's code never sees it. When the app
  opens, and when its window comes back into focus, it asks the API who is signed in (`GET /api/auth/me`).
- **When it ends:** a 401 on any request means the session ended or the account was deactivated: the sign-in page
  opens, says "Your session ended", and comes back to the page after signing in.
- **Signing out:** from the account menu, at once. The API clears the cookie and the sign-in page says "You're signed
  out." If the API doesn't answer, the person stays signed in, as the cookie can only be cleared by the API.

## Leads and customers

The Admin's screens for the quote requests and the customers they become (FR-L3–L5, FR-L7, FR-C1), from the approved
Leads design.

- **The list** (`/leads`, `?status=` and `?page=` in the address): every lead, newest first, opening on All; New,
  Contacted and Closed (Converted, Disqualified and Lost) beside it. Each row: the name and email, the property, its
  type, the status and when it came. Below 768 px the rows become cards.
- **One lead** (`/leads/:id`): the contact details, the property and the bill, the visitor's note as they wrote it,
  and its progress (received, contacted, then converted or closed, with each time). The buttons are what the API
  says the lead can become now: Mark as contacted happens at once and says Saved, then focus goes to Convert;
  Disqualify, Mark as lost and Convert ask first, as they close the lead for good. Edit corrects an open lead's name,
  email and phone; an email another open lead has shows under the field. If another Admin moved the lead meanwhile,
  the page says what it is now and loads it again; if their change was saved at the same moment as this one, the page
  keeps what it shows, says nothing was overwritten, and offers Reload.
- **Convert** names what it makes: a customer (or the existing customer with this email, whose account the
  installation joins), an installation at Survey at the property, and the time zone the API proposes from the state.
  It then opens the new installation.
- **Customers** (`/customers`, `?q=` and `?page=`): newest first, searched by part of a name or an email as you type
  (the address follows once typing pauses). One customer (`/customers/:id`): the contact, the status and why (it
  follows the installations), and the installations, each linking to its page and to the request it came from.

## Installations

The Admin's screens for the projects (FR-I1–I7), from the approved Installations design.

- **The list** (`/installations`, `?status=` and `?page=`): the last change first, opening on All; In progress, each
  stage, Active and Closed (Cancelled and Deactivated) beside it. Below 768 px the rows become cards.
- **One installation** (`/installations/:id`): its address, its customer and their status, a link to the request it
  came from, and four tabs (the arrow keys move between them):
  - **Overview:** the stages (the tracker), the next move, and the design and the time zone. The next move is a button
    when its condition is met; otherwise it is disabled, with the API's reason ("Record the system size and the panel
    count first."). Moving on happens at once and says Saved; Switch on asks first, naming the time zone the days will
    be counted in (its confirmation), and says the customer gets an email. The design (size, panels, inverter) and the
    time zone are edited in place, until the system is switched on; then each says Fixed at switch-on.
    Once Active, a **Device key** card shows how the system's key starts and when it was made (never the key), with
    Replace key… (or Make a key… for a system switched on before keys existed); once deactivated, that the key was
    deleted.
  - **Assignments:** each technician, their role, when assigned, and whether their part is complete (and, when an
    Admin marked it for them, who). Assign a technician picks an active technician and a role. Mark complete is
    offered at the part's stage; a part not completed can be removed.
  - **History:** every change, newest first: the status changes (who, when, a cancellation's reason), and the
    assignments made and completed.
  - **Production:** the system's month and year (see Production below); before switch-on, "Not switched on yet".
- **Cancel** (before Active, with a reason, which the history keeps) and **Deactivate** (once Active) ask first.
- **The device key, once** (BR-T2): switching on or replacing the key shows the whole key in a panel above the cards,
  with Copy (where the browser refuses, the key is selected for copying by hand) and Done; focus goes to it. It is
  kept in that page's state only, never in the query cache or the browser's storage, so it is gone once the page is
  left. Replace key… asks first, saying the old key stops working at once.
- **Every change sends the version it was made on** (`If-Match`, from the `ETag` the page last read) and keeps the
  answer's. A change the installation's state refuses (another Admin moved it meanwhile, say) shows why and loads it
  again. A change made on an older version (the API answers 409) keeps the page as it is, says nothing was
  overwritten, and offers Reload (BR-I4).

## My work

A technician's whole app, phone first (FR-I6), from the approved design.

- **The list** (`/my-work`): the installations they're assigned to, open work first: the property, the customer, their
  role, the stage, or when their part was completed.
- **One installation** (`/my-work/:id`): the property, the customer's name and phone (a link that calls), the stage,
  and their part: what it means, who else shares it, and a 48 px Mark my … complete button at its stage; otherwise,
  why not yet. An installation they aren't assigned to doesn't exist for them.
- **Under Users,** a technician's page lists their assignments for the Admin (FR-U4).

## Users

The Admin's screens for staff accounts (FR-U2, FR-U4), from the approved Users design.

- **The list** (`/users`, `?page=` past the first 20): every account, active ones first, by name, with its email,
  role, status (Active or Deactivated) and when it last signed in ("Never" before the first time); your own row says
  You. Only you: "No technicians yet". Below 768 px the rows become cards.
- **New technician:** name, email and a password; Generate fills in a strong one (14 characters, made in the browser
  with `crypto.getRandomValues`) and shows it. The form checks that the fields are filled and the email looks like
  one; the password rule is the API's, whose answer shows under the field. Once created, the dialog shows the email
  and the password this once, to give to the person in person, with Copy the password and Open their page.
- **One account** (`/users/:id`): its email, role, creation day and last sign-in. For someone else: Edit (name and
  email), Set a new password (which signs them out everywhere) and Deactivate (asked first); a deactivated account
  shows why it can't sign in and Reactivate. A saved change says so beside the buttons. Your own page has only Change
  password, so the office can't lock itself out. A technician's page lists their assignments: each installation,
  their role, its stage, and whether their part is complete.
- **Change password,** in the account menu for everyone: the current password and a new one. A wrong current one
  shows under its field and the session goes on; on success the dialog says so, you stay signed in here, and your
  other sessions end. It shares sign-in's limit of 10 password checks a minute; beyond it, the dialog asks to wait a
  minute.
- **The dialogs** are native modal `<dialog>`s: focus goes to the first field (or Cancel), Escape closes them and
  focus goes back to the button that opened them; a click outside doesn't close a form.

## Notifications

The Admin's screen for the emails the outbox couldn't send yet (FR-N2), from the approved design: those it is still
trying, and those it couldn't send in 24 hours of tries.

- **Still being tried**, above, only when there are any: read-only (the outbox sends them again on its own), newest
  try first, each with its next try, how often it goes again now ("Every 5 min now", from the API) and the tries so
  far; a row opens on the whole last error and when it gives up. One held back behind an unreachable mail server
  says so ("No try of its own yet"), with no error of its own. The 20 tried last, with the count; reloaded every
  30 seconds while the page is open.

- **The list** (`/notifications`, `?page=` past the first 20): newest failure first; which email (Welcome email, New
  lead alert), to whom (the office's alert names the lead it is about), when it last failed and after how many tries,
  and the start of the error. Nothing failed: "Nothing has failed". Below 768 px the rows become cards.
- **A row's details:** a click anywhere on the row opens them (the error's start is the button, for the keyboard):
  the whole error, the lead, when it was first and last tried, how many times, and who retried it before. A click
  inside them leaves them open, so the error can be selected.
- **Retry** sends one email again without asking: the row says "Sending again", focus moves to the next Retry, and
  the email leaves the list at the next load. If another Admin retried it first, the list reloads. **Retry all**
  asks first, then says how many are sending again. A retried email gets another 24 hours (BR-N2).
- **Its layout** measures the space the frame leaves it (a container query): under 960 px the lines wrap, so Retry
  stays in view down to the phone layout.

## Production

The Admin's screens for what the systems produced (FR-P2 to FR-P5), from the approved design. Charts are hand-drawn
SVG in the brand's tokens, with no chart library; energy is the sun's yellow, health its status colours. How a day
went is always the API's `health`, judged against the fleet that day (ADR 15): the app draws it, never decides it.

- **The fleet's day** (`/production`): the last day that has ended everywhere, and how many systems reported. A Night
  band, in both themes: what the fleet made against what it should have; the fleet's pace on a dial, against its
  30-day average; and the last 30 days, the pace as a line and how many systems needed a look as small bars, its
  lowest day noted ("the weather" when the count held). Then the health ring and its legend, a map of the states
  as tiles in each state's worst health (a list of states on a phone), and **Needs a look**: up to 20 systems that
  weren't Excellent, worst first, each with what it made against what it should on a strip that marks the fleet's
  pace; five at first, then Show all. A health or a state narrows the list (one at a time); a row opens that
  system's month. No systems running yet: "No production yet". Fewer than 10 reporting: no pace.
- **A system** (the installation's Production tab): Month or Year, with arrows from the switch-on month to the
  current one, kept in the address. The month: made, should have made, the share, and the best day (or the days
  with no readings); each day's target as an outlined column with its cap, what it made inside it, the shortfall
  hatched, the column's shade from its health (Excellent or Good full, Warning paler, Critical amber, no readings a
  dashed outline); a run of five or more Critical days reaching the last day is marked ("Critical since 21 Oct");
  and the running total, ahead or behind. The year: every day as a calendar, shaded by health, and each month
  against its target (a month has no health of its own, so its bar isn't judged). Each chart has **Show as a
  table**. Only days that have ended where the system stands are shown.
- **Tooltips** repeat what the words and tables already say, so nothing depends on hovering.

## The frame

- **A side bar** with the account's sections (the office's six, or My work for a technician); below 768 px, a top bar
  whose menu button opens the same navigation in a drawer (a native `<dialog>`: Escape or a click outside closes it).
  The navigation only hides links: the API checks the role on every request, and another role's page, opened from
  its address, shows Not allowed.
- **The account menu,** from the account button at the bottom of the side bar (initials, name and role), or from the
  initials in the phone's top bar: the email, the theme, Change password and Sign out, in a native popover.
- **Themes:** Light, Dark or System, chosen in the account menu, and kept in the browser for the next visit. System
  follows the device, as it changes. A script in `index.html` sets the theme before the first paint, so a dark device
  never flashes light first, the sign-in page included.
- **Focus:** after moving to a new screen, focus goes to its title, so a screen reader announces where you are; on
  a screen that loads its data first, when the title appears, unless focus has already moved into the screen. A
  "Skip to the content" link comes first.
- **Each page's title** shows in the browser's tab ("Leads · Solaris").

## The states every screen shares

Built once in `src/states/`; each screen gives only its own words:

| State | When |
|---|---|
| Loading | Until the first answer: rows in the shape of what is coming, no spinner over the page |
| Empty | The list has nothing; the screen says why and what fills it |
| Failed | The network or the server failed; Try again keeps the screen's filters. A later refresh that fails leaves the data shown |
| Not found | A wrong link, or a record that no longer exists (404) |
| Not allowed | Another role's page, opened from a typed or shared address (a technician on an office page, an Admin on My work), or data the API refused (403): says whose page it is, with the way to the account's own work |
| Changed by someone else | A 409 because the record changed since it was read: nothing is overwritten, and Reload shows the latest |

`QueryView` picks the state for a load (TanStack Query), so a screen draws only its data. Signed out is the
sign-in page.

## Talking to the API

- **On the app's own address:** the app calls `/api`. In development, Vite's server passes these requests to the
  API; in production, they will be served from one site. The session travels in an HttpOnly cookie, which the
  browser sends by itself and the app's code never reads.
- **Every failure is an `ApiError`** (`src/api/errors.ts`) with a kind a screen acts on: unreachable, invalid,
  signed out, forbidden, not found, conflict, too many requests, server, or unexpected (an answer the app doesn't
  understand). It carries the API's message when the API wrote one for people, the fields it refused (by their JSON
  names), its code and its trace id.
- **Answers are checked:** a request with a Zod schema fails as unexpected if the JSON doesn't match it, instead of
  passing a wrong shape to the screen.
- **Retries:** a load is tried once more when the network or the server failed; a 4xx answer is final. A change is
  never retried, so it can't be applied twice.

## Design

From the approved staff app design. The tokens, the core components, the app's components (text scale, segmented
choice, menu, status chips, tables and their pager, key-value lists, dialogs, states) and the fonts come from
[`../brand/`](../brand/README.md); the frame's layout is in `src/styles/shell.css`, the Users screens' in
`src/styles/users.css`, Production's in `src/styles/production.css`. Icons are Lucide, at a 1.5 line (2 in the small status chips).

## Running locally

Prerequisites: Node.js 22.13+, 24 or 26+, and the Solaris API running
([running locally](../../docs/operations.md#running-locally)) on `http://localhost:5228`, with the first Admin's
settings (`Admin__Name`, `Admin__Email`, `Admin__Password`) to sign in with.

Open the app at `http://localhost:5174/crm/` (the path it is deployed under). The session cookie is `Secure`, which
browsers accept over plain HTTP only from the local machine, so a phone on the network can't keep a session until the app is served over HTTPS.

```sh
npm install
npm run dev        # http://localhost:5174/crm/
```

## Configuration

| Variable | Purpose |
|---|---|
| `API_PROXY_TARGET` | Where the API runs, for the development and preview servers (`http://localhost:5228` if unset). Set it in `.env.local` (see `.env.example`). Read by the server only, never built into the app |

## Scripts

| Command | Does |
|---|---|
| `npm run dev` | Starts the development server, with hot reload |
| `npm run build` | Type-checks, then builds the app into `dist/` |
| `npm run preview` | Serves the built `dist/` locally, with the same `/api` pass-through |
| `npm test` | Runs the unit tests ([testing](../../docs/testing.md)) |
| `npm run lint` | Runs ESLint |

## Stack

React 19 · TypeScript · Vite 7 · Tailwind CSS 4 · React Router 7 · TanStack Query 5 · React Hook Form 7 · Zod 4 ·
Lucide icons · Vitest ([ADR 6](../../docs/adr/0006-staff-app-stack.md))
