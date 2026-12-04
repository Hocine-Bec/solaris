# Functional requirements

What Solaris must do (`FR-…`) and the business rules behind it (`BR-…`). This file describes behaviour, not
endpoints: routes and field names are defined by the API itself. Terms are defined in [domain](domain.md).

---

## Requirements

### Leads
- **FR-L1** — The public quote form (three steps: contact, property, qualification) creates a lead. The property
  is in the United States: its state is one of the 50 states or the District of Columbia, as a two-letter code.
- **FR-L2** — A duplicate submission doesn't create a second lead or send the emails again (BR-L1).
- **FR-L3** — Admin can list leads (paginated, filtered by status) and view one.
- **FR-L4** — Admin can change a lead's status within the allowed transitions (BR-L2).
- **FR-L5** — Admin can convert a lead (BR-L3).
- **FR-L6** — A new lead triggers two notifications: a welcome email to the lead and a new-lead alert to sales.
- **FR-L7** — Admin can correct an open lead's name, email and phone (a typo, or an email that bounced). The
  property and the visitor's note stay as they were sent.

### Customers
- **FR-C1** — Admin can list customers (paginated, searched by name or email) and view one with its installations.
- **FR-C2** — A customer's status follows its installations automatically (BR-C1); nobody sets it by hand.

### Installations
- **FR-I1** — Admin can list installations (paginated, filtered by status) and view one with its full status
  history and assignments.
- **FR-I2** — Admin can move an installation to the next stage, only through allowed transitions and only when
  the stage's conditions are met (BR-I1).
- **FR-I3** — Admin can cancel an installation before it is Active, with a reason, and deactivate an Active one
  (BR-I2).
- **FR-I4** — Admin can record the design: system size (kW), panel count, inverter type, and confirm the
  installation's time zone (BR-P4).
- **FR-I5** — Admin assigns technicians to an installation, each with a role: Surveyor, Installer or Inspector.
- **FR-I6** — A technician sees the installations they are assigned to and can mark their own assignment complete.
  Admin can mark any assignment complete on the technician's behalf; the history records who did it.
- **FR-I7** — Activation issues a device API key (shown once) and notifies the customer by email.

### Telemetry and production
- **FR-T1** — A device uploads a batch of up to 500 readings for its installation.
- **FR-T2** — Uploading a reading twice, or retrying a whole batch, never creates duplicates (BR-T1). The
  response says how many readings were accepted, how many were duplicates, and which were rejected and why.
- **FR-T3** — Late readings, up to 30 days old, are accepted and correct the affected days (BR-P3).
- **FR-P1** — Each installation has one production row per local day, added up from its readings: actual kWh. Its expected kWh (BR-P1) and its health (BR-P2) are worked out when the day is read: the first from the system's design, the second from the fleet's day, which a late reading for any system can move.
- **FR-P2** — **Fleet dashboard:** for the last day that has ended in every time zone the fleet covers, what the fleet
  made against what it should have, the number of installations per health status, those numbers per state, and up
  to 20 systems that weren't Excellent, worst first.
- **FR-P3** — **Month view:** daily actual vs expected production for one installation and one month, each day with
  its health (BR-P2) and whether it sent any readings. Only days that have ended in the installation's time zone
  are listed, so a day under way, or still to come, never reads as a day that made nothing.
- **FR-P4** — **Year view:** monthly totals, actual vs expected, for one installation and one year, and its days as
  in the month view.
- **FR-P5** — **Fleet trend:** for each day in a range of up to 92 days, the fleet's ratio (BR-P2) and how many
  systems weren't Excellent, up to the last day that has ended everywhere.

### Notifications
- **FR-N1** — Every notification (FR-L6, FR-I7) is delivered at least once, even if the mail server is down for
  hours or the API crashes (BR-N1, BR-N2).
- **FR-N2** — Admin can list the notifications that failed permanently and retry them, and see those still being retried (or held back while the mail server can't be reached), with their last error, their next attempt and how often they are tried again.

### Users and security
- **FR-U1** — Staff log in with an email and a password and receive a token.
- **FR-U2** — Admin creates technician accounts and can deactivate users.
- **FR-U3** — The first Admin account is created from configuration at startup; there are no default passwords
  in the code.
- **FR-U4** — Admin can open a technician's page: the account, and the installations they are assigned to, each
  with their role and whether their part is complete.

---

## Business rules

### Leads
- **BR-L1 Duplicate leads.** A lead is *open* while its status is New or Contacted. Only one open lead may exist
  per email address (case-insensitive). A submission for an email that already has an open lead returns the
  existing lead's id (HTTP 200): no new lead, no new emails. This holds even when the same form is submitted
  many times at the same moment. A new lead *is* allowed once the previous one is Converted, Disqualified or Lost.
- **BR-L2 Lead transitions.** New → Contacted; New or Contacted → Disqualified or Lost; Contacted → Converted
  (only through conversion). Converted, Disqualified and Lost are final. Each transition records its timestamp.
- **BR-L3 Conversion.** Converting a Contacted lead creates, in **one transaction**, a customer (status Prospect)
  and an installation (status Survey) at the lead's address, and links the lead to the customer. If a customer
  already has the lead's email (whatever its case), the installation is added to that customer, whose details stay
  as they are: a returning customer is one customer. A lead can be converted once; a second attempt is rejected,
  even if both arrive at the same moment.

### Installations
- **BR-I1 Stage transitions and their conditions.**

  | From → To | Condition |
  |---|---|
  | Survey → Design | A Surveyor assignment exists and is completed |
  | Design → Permits | System size > 0 kW and panel count > 0 are recorded |
  | Permits → Installation | At least one Installer is assigned |
  | Installation → Inspection | All Installer assignments are completed |
  | Inspection → Active | An Inspector assignment exists and is completed |

  No skipping stages, no going backwards.
- **BR-I2 Cancel and deactivate.** Cancelled is allowed from any stage before Active and needs a reason.
  Deactivated is allowed only from Active and revokes the device API key. Both are final.
- **BR-I3 History.** Every status change is recorded: from, to, who, when, and an optional note. History is
  never edited.
- **BR-I4 Concurrent edits.** If two people change the same installation at the same time (two stage changes, or
  a stage change and a cancellation), exactly one succeeds. The other gets a conflict (HTTP 409) and must reload.
  An update is never silently overwritten.

### Customers
- **BR-C1 Customer status.** *Prospect*: created by conversion, no installation Active yet. *Active*: at least one
  installation is Active. *Inactive*: no installation is in progress or Active (all are Cancelled or
  Deactivated). The status is recalculated whenever one of the customer's installations changes status.

### Telemetry
- **BR-T1 One reading per slot.** A reading is the energy produced in one 15-minute slot; slots start at :00,
  :15, :30 and :45 (UTC). There is one reading per installation per slot: the first one wins, and later copies
  count as duplicates. A reading is rejected if:
  - its timestamp isn't aligned to a slot
  - it is in the future
  - it is older than 30 days
  - its value is negative
  - its value is above the physical maximum: system size (kW) × 0.25 h × 1.1
- **BR-T2 Who may upload.** Only Active installations accept readings, and only through that installation's API
  key. Keys are stored hashed. A revoked key stops working immediately.

### Production and health
- **BR-P1 Expected production.** Expected daily kWh = system size (kW) × peak sun hours for the month in the
  installation's state × 0.80.

  The peak sun hours come from a table of monthly averages per state (`Domain/Common/PeakSunHours.cs`), read from
  the lab's published solar data for one representative city per state: the most populous, and Washington for the
  District of Columbia. Every city, its coordinates, the numbers and the source of each row are in
  `docs/data/peak-sun-hours.json`, which the table is generated from. Weather isn't modelled: these are long-term
  averages, so a cloudy week makes a system look worse than it is, which is why BR-P2 judges a system against the
  fleet rather than against this table alone.
- **BR-P2 Health.** A day's ratio = actual ÷ expected (BR-P1). Health compares that ratio with **the fleet's**
  for the same day, not with the expected production alone: the weather moves every system together, so a cloudy
  week would otherwise read as a fleet of broken systems ([ADR 15](adr/0015-health-against-the-fleet.md)).

  The day's **fleet ratio** is the median of the ratios of every installation that was switched on that day and
  reported at least one reading, nationwide; one deactivated since still counts for the days it ran. Systems that reported nothing are left out of it: they are Offline, and would
  otherwise drag the middle down. With fewer than **10** reporting systems there is no meaningful middle, and the
  ratio is judged on its own.

  | Health | Rule |
  |---|---|
  | Excellent | ratio ≥ 0.90 × the fleet's |
  | Good | 0.80 × the fleet's ≤ ratio < 0.90 × the fleet's |
  | Warning | 0.60 × the fleet's ≤ ratio < 0.80 × the fleet's |
  | Critical | below 0.60 × the fleet's, and some readings exist |
  | Offline | no readings at all for that day |

  So health answers "is this system keeping pace with its neighbours", not "is it producing a lot": on a dark day a
  system that made little alongside everyone else is healthy, and a system that fell behind the others on a bright
  day is not, even if it met the table. A system that is switched on during a day isn't judged on that day's
  predecessors: it wasn't there to produce anything.
- **BR-P3 Late data.** When readings arrive for a past day, that day's rollup is recalculated, and so is the fleet's
  median for that date (BR-P2), which every system's health that day is judged against. Recalculating the same day
  twice gives the same result.
- **BR-P4 Local days.** Every installation has a time zone, proposed from its state when it is created and
  confirmed by Admin until the installation is Active; after that it can't change. Its readings are counted per
  local day in that zone, so a day has 92, 96 or 100 fifteen-minute slots (daylight-saving changes; zones without
  daylight saving always have 96). A day is checked for Offline once it has ended in that zone.

### Notifications
- **BR-N1 Never lost.** A notification is recorded in the **same database transaction** as the event that causes
  it (a lead created, an installation activated). If the event is saved, its notification exists; if the event
  fails, no notification exists.
- **BR-N2 Retries.** Failed sends are retried with growing delays for up to 24 hours. After that, the
  notification is marked Failed and shown to Admin (FR-N2). An Admin's retry sends it again at once and gives it
  another 24 hours on the same schedule. Delivery is *at least once*: a rare duplicate email after a crash is
  acceptable; a lost one is not.

### Security
- **BR-S1 Public form.** The public lead endpoint accepts at most 5 submissions per minute per IP address; beyond
  that it answers HTTP 429.
- **BR-S2 Everything else requires authentication.** Staff endpoints use roles, device endpoints use API keys,
  the background-jobs dashboard isn't exposed outside Development, and CORS allows only configured origins.

---

## Out of scope for v1

| Not in v1 | Why |
|---|---|
| Proposals, pricing, contracts, financing | A large domain of its own, and not what v1 is about |
| Payments, billing, invoices | Same |
| Documents and file upload (permits, photos) | Planned after v1: the permit, the inspection certificate and warranties kept as proof for each stage. v1 records each stage's status only |
| Customer portal, customer logins | A frontend product rather than backend depth |
| Weather data and weather APIs | Expected production uses fixed monthly sun hours (BR-P1) |
| Equipment inventory | Planned after v1 |
| Support tickets | Planned after v1: automatic tickets for unhealthy systems |
| Multiple companies (multi-tenant), mobile apps, SMS | Not needed |
