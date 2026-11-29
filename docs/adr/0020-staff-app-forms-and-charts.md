# 20. The staff app's forms with React Hook Form and Zod; its charts drawn by hand

**Status:** Accepted · **Last changed:** 2026-11-29

**Context:** The staff app ([ADR 6](0006-staff-app-stack.md)) has forms on most screens (signing in, accounts,
leads, an installation's design and its dialogs) and, on Production, charts: a health ring, a pace dial, a 30-day
line, a map of the states, a month's columns, a year's calendar and its months (FR-P2 to FR-P5).

## Options
- **A.** Forms with React Hook Form and Zod (through `@hookform/resolvers`); charts as SVG written for each chart, in
  the brand's tokens, with no chart library.
- **B.** Forms as A; charts with a library such as Recharts.
- **C.** Forms with each screen's own state and checks; charts as A.

## Decision
**A.** One Zod schema per form checks it as the user types and builds the payload, the same library that checks
the API's answers, and React Hook Form keeps a form's state without a render on every key. The charts are a handful
of simple shapes, each drawn once (`src/production/FleetCharts.tsx`, `src/production/SystemProduction.tsx`), so the
approved design is drawn exactly, in the same tokens as the rest of the app, light and dark, with no package to
download or keep up. Recharts was the plan, to be asked about with its size: its 3.11.2 release is 8,932,805 bytes
unpacked, and brings Redux Toolkit, Immer and react-redux with it, for a few charts that would still need restyling.

## Trade-offs
The chart code is ours to maintain: axes, scales, tooltips and phone layouts are written by hand, and nothing
renders them in CI (ADR 6), so they are checked in a browser. Each chart has a table view, so its numbers don't
depend on the drawing. What the charts show is worked out in plain functions (`src/production/view.ts`), unit-tested
like the rest of the client's logic.

## Alternative that could also work
**B**, if the app grows many more charts, or ones that need zooming, brushing or live updates: a library pays for
itself there. **C** suits an app with one or two forms; with a dozen, each would repeat the same state, errors and
submit handling.
