import type { FleetDay, FleetTrendDay, Health, SystemDay } from '../api/production';
import { HEALTHS } from '../api/production';

/*
 * The production screens' arithmetic, from the approved design: what the API's numbers become on the page. How a day
 * went is never decided here; it is the API's `health` (BR-P2, ADR 15), and the page only draws it.
 */

const MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];

export const monthName = (month: number) => MONTHS[month - 1];

/** "27 Nov" */
export const shortDay = (iso: string) => `${Number(iso.slice(8, 10))} ${MONTHS[Number(iso.slice(5, 7)) - 1].slice(0, 3)}`;

/** "Thursday 27 November": the day is a local date, so it is read as one, in no time zone */
export const longDay = (iso: string) => {
  const date = new Date(`${iso}T12:00:00Z`);
  return `${date.toLocaleDateString('en-GB', { weekday: 'long', timeZone: 'UTC' })} ${Number(iso.slice(8, 10))} ${MONTHS[Number(iso.slice(5, 7)) - 1]}`;
};

/** "1,236.4" */
export const kwh = (n: number) => n.toLocaleString('en-US', { minimumFractionDigits: 1, maximumFractionDigits: 1 });

/** "93%" */
export const pct = (ratio: number) => `${Math.round(ratio * 100)}%`;

/** What each health means on the page, against the fleet's pace (BR-P2) */
export const HEALTH_LINE: Record<Health, string> = {
  Excellent: 'At least 90% of the pace',
  Good: '80 to 90% of the pace',
  Warning: '60 to 80% of the pace',
  Critical: 'Under 60% of the pace',
  Offline: 'Sent nothing that day',
};

export type Counts = Record<Health, number>;

export const countsOf = (list: FleetDay['counts']): Counts =>
  Object.fromEntries(HEALTHS.map(h => [h, list.find(c => c.health === h)?.count ?? 0])) as Counts;

/** The worst health a state has a system at: its tile's colour, so one fault shows in a state that is mostly fine */
export const worstOf = (counts: Counts): Health | null => [...HEALTHS].reverse().find(h => counts[h] > 0) ?? null;

/** The trend's 30 days, ending on the fleet's day (both included) */
export function trendRange(lastDay: string, days = 30): { from: string; to: string } {
  const to = new Date(`${lastDay}T00:00:00Z`);
  const from = new Date(to);
  from.setUTCDate(from.getUTCDate() - (days - 1));
  return { from: from.toISOString().slice(0, 10), to: lastDay };
}

/** The pace's average over the days before the last, those that had one; null when none did */
export function averagePace(days: readonly FleetTrendDay[]): number | null {
  const paces = days.slice(0, -1).map(d => d.fleetMedianRatio).filter((p): p is number => p !== null);
  return paces.length ? paces.reduce((a, p) => a + p, 0) / paces.length : null;
}

/** "+1 point on its 30-day average (92%)", "Level with …", "−3 points on …" */
export function paceAgainstAverage(pace: number, average: number): string {
  const diff = Math.round(pace * 100) - Math.round(average * 100);
  const lead = diff === 0 ? 'Level with' : `${diff > 0 ? '+' : '−'}${Math.abs(diff)} ${Math.abs(diff) === 1 ? 'point' : 'points'} on`;
  return `${lead} its 30-day average (${pct(average)})`;
}

/** The day with the lowest pace: the trend's note says what happened there */
export function lowestPace(days: readonly FleetTrendDay[]): number | null {
  let low: number | null = null;
  days.forEach((d, i) => {
    if (d.fleetMedianRatio !== null && (low === null || d.fleetMedianRatio < days[low].fleetMedianRatio!)) low = i;
  });
  return low;
}

/** A filter on the list of systems needing a look: one at a time, a health or a state */
export type LookFilter = { kind: 'health'; value: Health } | { kind: 'state'; value: string } | null;

export const matches = (filter: LookFilter, row: FleetDay['worst'][number]) =>
  filter === null || (filter.kind === 'health' ? row.health === filter.value : row.address.state === filter.value);

/** How a day's column is drawn: from its health, so a dark day the whole fleet shared isn't a bad one (ADR 15) */
export type DayTone = 'full' | 'mid' | 'low' | 'off';

export const toneOf = (day: Pick<SystemDay, 'health' | 'reported'>): DayTone =>
  !day.reported ? 'off' : day.health === 'Critical' ? 'low' : day.health === 'Warning' ? 'mid' : 'full';

/** The calendar's shade: one per health, Excellent fullest */
export const calendarClass = (day: Pick<SystemDay, 'health' | 'reported'>) =>
  !day.reported ? 'cx' : ({ Excellent: 'c4', Good: 'c3', Warning: 'c2', Critical: 'c1', Offline: 'cx' } as const)[day.health];

/**
 * The run of Critical days that reaches the last day listed, traced back to where it began: days with no readings
 * inside it don't end it. Null when the last day that reported wasn't Critical.
 */
export function criticalSince(days: readonly SystemDay[]): string | null {
  let start: string | null = null;
  for (let i = days.length - 1; i >= 0; i--) {
    const d = days[i];
    if (!d.reported) continue;
    if (d.health !== 'Critical') break;
    start = d.day;
  }
  return start;
}

/** The day that made the most, of those that reported */
export const bestDay = (days: readonly SystemDay[]) =>
  days.filter(d => d.reported).reduce<SystemDay | null>((best, d) => (best === null || d.actualKwh > best.actualKwh ? d : best), null);

/** What it had made by each day, and what it should have, day by day */
export function runningTotals(days: readonly SystemDay[]) {
  let actual = 0;
  let expected = 0;
  return days.map(d => ({ day: d.day, actual: (actual += d.actualKwh), expected: (expected += d.expectedKwh) }));
}

/** An axis's top: above the highest value with some room, on a round step */
export const axisTop = (max: number, step: number) => Math.max(step, Math.ceil((max * 1.12) / step) * step);

/** The days of a month, 1 to its last */
export const daysInMonth = (year: number, month: number) => new Date(Date.UTC(year, month, 0)).getUTCDate();

/** What the Production tab shows, kept in the address: ?month=2026-11 or ?year=2026 */
export type Period = { view: 'month'; year: number; month: number } | { view: 'year'; year: number };

/** The period in the address, or null when there is none (or it isn't one) */
export function periodFrom(params: URLSearchParams): Period | null {
  const month = params.get('month')?.match(/^(\d{4})-(\d{2})$/);
  if (month) {
    const [y, m] = [Number(month[1]), Number(month[2])];
    if (y >= 2000 && y <= 2100 && m >= 1 && m <= 12) return { view: 'month', year: y, month: m };
  }
  const year = params.get('year')?.match(/^(\d{4})$/);
  if (year && Number(year[1]) >= 2000 && Number(year[1]) <= 2100) return { view: 'year', year: Number(year[1]) };
  return null;
}

export const periodParam = (p: Period): [string, string] =>
  p.view === 'month' ? ['month', `${p.year}-${String(p.month).padStart(2, '0')}`] : ['year', String(p.year)];

export function stepPeriod(p: Period, by: 1 | -1): Period {
  if (p.view === 'year') return { view: 'year', year: p.year + by };
  const index = p.year * 12 + (p.month - 1) + by;
  return { view: 'month', year: Math.floor(index / 12), month: (index % 12) + 1 };
}

/** Month and year compare as "yyyy-MM"; a year as its first month */
const keyOf = (p: Period) => (p.view === 'month' ? p.year * 12 + p.month - 1 : p.year * 12);

/** Whether there is anything before this period (from the switch-on) or after it (up to today), for the arrows */
export function canStep(p: Period, by: 1 | -1, switchedOn: string, today: string): boolean {
  const on = { year: Number(switchedOn.slice(0, 4)), month: Number(switchedOn.slice(5, 7)) };
  const now = { year: Number(today.slice(0, 4)), month: Number(today.slice(5, 7)) };
  if (p.view === 'year') return by < 0 ? p.year > on.year : p.year < now.year;
  return by < 0 ? keyOf(p) > on.year * 12 + on.month - 1 : keyOf(p) < now.year * 12 + now.month - 1;
}

/**
 * The trend's note on its lowest day, when that day stands out (10 points or more under the average): and whether it
 * reads as the weather, the pace falling for everyone while the count needing a look stayed about the same (ADR 15).
 */
export function lowDayNote(days: readonly FleetTrendDay[]): { index: number; weather: boolean } | null {
  const index = lowestPace(days);
  const average = averagePace(days);
  if (index === null || average === null || Math.round(average * 100) - Math.round(days[index].fleetMedianRatio! * 100) < 10) return null;
  const counts = days.map(d => d.needsALook).sort((a, b) => a - b);
  const middle = counts[Math.floor(counts.length / 2)];
  return { index, weather: days[index].needsALook <= middle + 1 };
}

/** Today's date where the system stands (yyyy-MM-dd): its days are local days (BR-P4) */
export const localToday = (timeZone: string, now: Date = new Date()) =>
  new Intl.DateTimeFormat('en-CA', { timeZone, year: 'numeric', month: '2-digit', day: '2-digit' }).format(now);

/** The day before, as yyyy-MM-dd */
export const dayBefore = (iso: string) => {
  const date = new Date(`${iso}T00:00:00Z`);
  date.setUTCDate(date.getUTCDate() - 1);
  return date.toISOString().slice(0, 10);
};
