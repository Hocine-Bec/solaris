import { describe, expect, it } from 'vitest';
import type { FleetTrendDay, SystemDay } from '../api/production';
import {
  averagePace, axisTop, bestDay, calendarClass, canStep, countsOf, criticalSince, dayBefore, localToday, longDay, lowDayNote, lowestPace,
  matches, paceAgainstAverage, periodFrom, periodParam, runningTotals, shortDay, stepPeriod, toneOf, trendRange, worstOf,
} from './view';

const day = (iso: string, health: SystemDay['health'], actualKwh = 10, reported = health !== 'Offline'): SystemDay =>
  ({ day: iso, actualKwh, expectedKwh: 20, reported, health });
const trend = (paces: (number | null)[]): FleetTrendDay[] =>
  paces.map((p, i) => ({ day: `2026-11-${String(i + 1).padStart(2, '0')}`, installations: 40, reporting: 39, fleetMedianRatio: p, needsALook: 5 }));

describe('days', () => {
  it('writes a local day as it is, whatever the browser\'s zone', () => {
    expect(shortDay('2026-11-27')).toBe('27 Nov');
    expect(longDay('2026-11-27')).toBe('Friday 27 November');
  });

  it('takes the 30 days ending on the fleet\'s day, across a month', () => {
    expect(trendRange('2026-11-27')).toEqual({ from: '2026-10-29', to: '2026-11-27' });
  });

  it('knows the date where the system stands, and the day before it', () => {
    const now = new Date('2026-11-28T05:30:00Z');
    expect(localToday('America/Chicago', now)).toBe('2026-11-27');
    expect(localToday('America/New_York', now)).toBe('2026-11-28');
    expect(dayBefore('2026-03-01')).toBe('2026-02-28');
  });
});

describe('the pace', () => {
  it('averages the days before the last that had one', () => {
    expect(averagePace(trend([0.9, null, 0.8, 0.5]))).toBeCloseTo(0.85);
    expect(averagePace(trend([null, 0.9]))).toBeNull();
  });

  it('says how far the day is from its average, in whole points', () => {
    expect(paceAgainstAverage(0.93, 0.92)).toBe('+1 point on its 30-day average (92%)');
    expect(paceAgainstAverage(0.55, 0.92)).toBe('−37 points on its 30-day average (92%)');
    expect(paceAgainstAverage(0.921, 0.92)).toBe('Level with its 30-day average (92%)');
  });

  it('finds the lowest day, skipping those without a pace', () => {
    expect(lowestPace(trend([0.9, null, 0.55, 0.78]))).toBe(2);
    expect(lowestPace(trend([null, null]))).toBeNull();
  });

  it('notes the lowest day only when it stands out, as the weather when the count held', () => {
    const days = trend([0.92, 0.93, 0.55, 0.91, 0.94]);
    expect(lowDayNote(days)).toEqual({ index: 2, weather: true });
    expect(lowDayNote(days.map((d, i) => (i === 2 ? { ...d, needsALook: 30 } : d)))).toEqual({ index: 2, weather: false });
    expect(lowDayNote(trend([0.92, 0.88, 0.91, 0.9]))).toBeNull();
  });
});

describe('health', () => {
  it('counts every health, and a state takes its worst', () => {
    const counts = countsOf([{ health: 'Excellent', count: 4 }, { health: 'Offline', count: 1 }]);
    expect(counts).toEqual({ Excellent: 4, Good: 0, Warning: 0, Critical: 0, Offline: 1 });
    expect(worstOf(counts)).toBe('Offline');
    expect(worstOf({ ...counts, Offline: 0 })).toBe('Excellent');
  });

  it('narrows the list by a health or a state', () => {
    const row = { health: 'Critical', address: { state: 'AZ' } } as Parameters<typeof matches>[1];
    expect(matches(null, row)).toBe(true);
    expect(matches({ kind: 'health', value: 'Critical' }, row)).toBe(true);
    expect(matches({ kind: 'state', value: 'CA' }, row)).toBe(false);
  });

  it('draws a day from its health, not from its target', () => {
    expect(toneOf(day('2026-11-09', 'Excellent', 3))).toBe('full');
    expect(toneOf(day('2026-11-09', 'Good'))).toBe('full');
    expect(toneOf(day('2026-11-09', 'Warning'))).toBe('mid');
    expect(toneOf(day('2026-11-09', 'Critical'))).toBe('low');
    expect(toneOf(day('2026-11-09', 'Offline'))).toBe('off');
    expect([calendarClass(day('2026-11-09', 'Good')), calendarClass(day('2026-11-09', 'Offline'))]).toEqual(['c3', 'cx']);
  });
});

describe('a system\'s days', () => {
  it('traces the Critical run back to where it began, through days with no readings', () => {
    const days = [day('2026-11-01', 'Good'), day('2026-11-02', 'Critical'), day('2026-11-03', 'Offline'), day('2026-11-04', 'Critical')];
    expect(criticalSince(days)).toBe('2026-11-02');
    expect(criticalSince([...days, day('2026-11-05', 'Warning')])).toBeNull();
    expect(criticalSince([])).toBeNull();
  });

  it('finds the best day among those that reported', () => {
    expect(bestDay([day('2026-11-01', 'Good', 12), day('2026-11-02', 'Excellent', 30), day('2026-11-03', 'Offline', 0)])?.day).toBe('2026-11-02');
    expect(bestDay([day('2026-11-03', 'Offline', 0)])).toBeNull();
  });

  it('adds up what it made and what it should have, day by day', () => {
    expect(runningTotals([day('2026-11-01', 'Good', 12), day('2026-11-02', 'Good', 8)]).map(t => [t.actual, t.expected])).toEqual([[12, 20], [20, 40]]);
  });

  it('rounds an axis up past its highest value', () => {
    expect(axisTop(41.5, 10)).toBe(50);
    expect(axisTop(0, 10)).toBe(10);
  });
});

describe('the period in the address', () => {
  it('reads a month or a year, and nothing else', () => {
    expect(periodFrom(new URLSearchParams('month=2026-10'))).toEqual({ view: 'month', year: 2026, month: 10 });
    expect(periodFrom(new URLSearchParams('year=2025'))).toEqual({ view: 'year', year: 2025 });
    for (const bad of ['month=2026-13', 'month=26-10', 'year=1999', 'year=abc', ''])
      expect(periodFrom(new URLSearchParams(bad))).toBeNull();
  });

  it('writes it back, and steps across a year\'s end', () => {
    expect(periodParam({ view: 'month', year: 2026, month: 3 })).toEqual(['month', '2026-03']);
    expect(stepPeriod({ view: 'month', year: 2026, month: 1 }, -1)).toEqual({ view: 'month', year: 2025, month: 12 });
    expect(stepPeriod({ view: 'month', year: 2025, month: 12 }, 1)).toEqual({ view: 'month', year: 2026, month: 1 });
    expect(stepPeriod({ view: 'year', year: 2026 }, -1)).toEqual({ view: 'year', year: 2025 });
  });

  it('stops the arrows at the switch-on and at today', () => {
    const month = { view: 'month', year: 2026, month: 3 } as const;
    expect(canStep(month, -1, '2026-03-12', '2026-11-27')).toBe(false);
    expect(canStep(month, 1, '2026-03-12', '2026-11-27')).toBe(true);
    expect(canStep({ view: 'month', year: 2026, month: 11 }, 1, '2026-03-12', '2026-11-27')).toBe(false);
    expect(canStep({ view: 'year', year: 2026 }, -1, '2025-06-01', '2026-11-27')).toBe(true);
    expect(canStep({ view: 'year', year: 2026 }, 1, '2025-06-01', '2026-11-27')).toBe(false);
  });
});
