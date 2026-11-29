import { useState, type ReactNode } from 'react';
import { useQuery } from '@tanstack/react-query';
import { useSearchParams } from 'react-router-dom';
import { ChevronLeft, ChevronRight, Sun, Table2 } from 'lucide-react';
import { fetchMonth, fetchYear, monthKey, yearKey, type MonthProduction, type SystemDay, type YearProduction } from '../api/production';
import type { Installation } from '../api/installations';
import { Icon } from '../components/Icon';
import { Empty } from '../states/States';
import { QueryView } from '../states/QueryView';
import { HealthChip } from './FleetCharts';
import { TipArea } from './Tip';
import {
  axisTop, bestDay, calendarClass, canStep, criticalSince, dayBefore, daysInMonth, kwh, localToday, monthName, pct, periodFrom,
  periodParam, runningTotals, shortDay, stepPeriod, toneOf, type Period,
} from './view';

/*
 * A system's month and year (FR-P3, FR-P4), on its installation's Production tab, from the approved design. Each day
 * is drawn from its health, judged against the fleet that day (ADR 15): the target as an outlined column with its cap,
 * what it made inside it, the shortfall hatched. The period is in the address (?month=2026-11, ?year=2026).
 */

const switchedOn = (i: Installation) => i.status === 'Active' || i.status === 'Deactivated';

export function SystemProduction({ installation }: { installation: Installation }) {
  const [params, setParams] = useSearchParams();
  if (!switchedOn(installation) || !installation.activatedAt)
    return <Empty icon={Sun} title="Not switched on yet">Once the system is switched on, its production appears here, from its first full day.</Empty>;

  const zone = installation.timeZone.id;
  const today = localToday(zone);
  const onDay = localToday(zone, new Date(installation.activatedAt));
  const lastEnded = dayBefore(today);
  const period: Period = periodFrom(params) ?? { view: 'month', year: Number(lastEnded.slice(0, 4)), month: Number(lastEnded.slice(5, 7)) };
  const go = (p: Period) => setParams(prev => {
    const next = new URLSearchParams(prev);
    next.delete('month');
    next.delete('year');
    next.set(...periodParam(p));
    return next;
  }, { replace: true });

  return (
    <TipArea className="p-system">
      <div className="prod-bar">
        <div className="seg" role="radiogroup" aria-label="Show">
          {(['month', 'year'] as const).map(v => (
            <label key={v}>
              <input type="radio" name="pv" value={v} checked={period.view === v}
                onChange={() => go(v === 'year' ? { view: 'year', year: period.year } : { view: 'month', year: period.year, month: period.view === 'month' ? period.month : (period.year === Number(lastEnded.slice(0, 4)) ? Number(lastEnded.slice(5, 7)) : 12) })} />
              {v === 'month' ? 'Month' : 'Year'}
            </label>
          ))}
        </div>
        <span className="period">
          <button className="btn btn-quiet btn-icon btn-sm" type="button" aria-label={`Previous ${period.view}`} disabled={!canStep(period, -1, onDay, lastEnded)} onClick={() => go(stepPeriod(period, -1))}><Icon icon={ChevronLeft} /></button>
          <b aria-live="polite">{period.view === 'month' ? `${monthName(period.month)} ${period.year}` : period.year}</b>
          <button className="btn btn-quiet btn-icon btn-sm" type="button" aria-label={`Next ${period.view}`} disabled={!canStep(period, 1, onDay, lastEnded)} onClick={() => go(stepPeriod(period, 1))}><Icon icon={ChevronRight} /></button>
        </span>
      </div>
      {period.view === 'month'
        ? <MonthView id={installation.id} year={period.year} month={period.month} onDay={onDay} />
        : <YearView id={installation.id} year={period.year} onDay={onDay} lastEnded={lastEnded} />}
    </TipArea>
  );
}

function Stats({ made, expected, extra }: { made: number; expected: number; extra: [string, ReactNode, string] }) {
  return (
    <div className="p-stats">
      <div><p className="label">Made</p><b>{kwh(made)}<small>kWh</small></b></div>
      <div><p className="label">Should have made</p><b>{kwh(expected)}<small>kWh</small></b></div>
      <div><p className="label">Of what it should</p><b>{expected > 0 ? pct(made / expected) : '—'}</b></div>
      <div><p className="label">{extra[0]}</p><b>{extra[1]}</b><p>{extra[2]}</p></div>
    </div>
  );
}

function TableToggle({ table, onToggle }: { table: boolean; onToggle: () => void }) {
  return (
    <button className="btn btn-quiet btn-sm" type="button" aria-pressed={table} onClick={onToggle}>
      <Icon icon={Table2} />{table ? 'Show as a chart' : 'Show as a table'}
    </button>
  );
}

// ---- The month

function MonthView({ id, year, month, onDay }: { id: number; year: number; month: number; onDay: string }) {
  const query = useQuery({ queryKey: monthKey(id, year, month), queryFn: ({ signal }) => fetchMonth(id, year, month, signal) });
  return (
    <QueryView query={query} what="this month's production" isEmpty={m => m.days.length === 0}
      empty={<div className="state-inline p-gap">No ended days in {monthName(month)} {year} while this system was switched on.</div>}>
      {m => <MonthBody m={m} onDay={onDay} />}
    </QueryView>
  );
}

function MonthBody({ m, onDay }: { m: MonthProduction; onDay: string }) {
  const [table, setTable] = useState(false);
  const off = m.days.filter(d => !d.reported).length;
  const best = bestDay(m.days);
  const extra: [string, ReactNode, string] = off
    ? ['Days with no readings', `${off}`, `of ${m.days.length} days`]
    : ['Best day', best ? <>{kwh(best.actualKwh)}<small>kWh</small></> : '—', best ? shortDay(best.day) : ''];
  return (
    <>
      <Stats made={m.actualKwh} expected={m.expectedKwh} extra={extra} />
      <div className="p-chart">
        <div className="p-chart-head">
          <p className="label">Each day</p>
          {!table && (
            <div className="p-key">
              <span><i className="k-tgt" />Target</span><span><i className="k-short" />Short of it</span>
              <span><i className="k-full" />Excellent or Good</span><span><i className="k-mid" />Warning</span><span><i className="k-low" />Critical</span>
              {off > 0 && <span><i className="k-off" />No readings</span>}
            </div>
          )}
          <TableToggle table={table} onToggle={() => setTable(t => !t)} />
        </div>
        {table ? <DaysTable days={m.days} /> : <MonthChart m={m} onDay={onDay} />}
      </div>
    </>
  );
}

/** A column: its target outlined with a cap, what it made filling it from the bottom, the shortfall hatched */
function Column({ cx, gw, yE, yA, y0, tone, pattern, part }: { cx: number; gw: number; yE: number; yA: number; y0: number; tone: string; pattern: string; part?: boolean }) {
  const x0 = cx - gw / 2, inset = 2.5, w = gw - inset * 2;
  return (
    <>
      <rect className={`tgt${part ? ' part' : ''}`} x={x0} y={yE} width={gw} height={y0 - yE} rx="3.5" />
      {yA > yE + 1 && <rect className="short" x={x0 + inset} y={yE} width={w} height={yA - yE} fill={`url(#${pattern})`} />}
      <rect className={`bar ${tone}`} x={x0 + inset} y={yA} width={w} height={Math.max(y0 - yA, 1.5)} rx="2" />
      <line className="cap" x1={x0 - 1.5} x2={x0 + gw + 1.5} y1={yE} y2={yE} />
    </>
  );
}

const ShortPattern = ({ id }: { id: string }) => (
  <pattern id={id} width="5" height="5" patternUnits="userSpaceOnUse" patternTransform="rotate(45)"><line x1="0" y1="0" x2="0" y2="5" className="short-l" /></pattern>
);

function MonthChart({ m, onDay }: { m: MonthProduction; onDay: string }) {
  const W = 760, H = 250, L = 38, T = 34, B = 26, n = daysInMonth(m.year, m.month), bw = (W - L) / n;
  const byDay = new Map(m.days.map(d => [Number(d.day.slice(8, 10)), d]));
  const top = axisTop(Math.max(...m.days.map(d => Math.max(d.actualKwh, d.expectedKwh)), 10), 10);
  const yOf = (v: number) => H - B - (v / top) * (H - B - T);
  const first = Number(m.days[0].day.slice(8, 10)), last = Number(m.days[m.days.length - 1].day.slice(8, 10));

  // The note: a run of Critical days reaching the last day, if it is five days or longer; else the best day
  const since = criticalSince(m.days);
  const sinceDay = since ? Number(since.slice(8, 10)) : null;
  const longRun = sinceDay !== null && last - sinceDay >= 4;
  const allMonth = longRun && sinceDay === first && m.days[0].day !== onDay;
  const best = longRun ? null : bestDay(m.days);
  const x0 = L + ((sinceDay ?? 1) - 1) * bw, x1 = L + last * bw;

  // The running total: what it had made by each day against what it should have
  const totals = runningTotals(m.days);
  const RH = 120, RT = 16, RB = 22;
  const end = totals[totals.length - 1];
  const rmax = Math.max(end.actual, end.expected, 1) * 1.08;
  const ry = (v: number) => RH - RB - (v / rmax) * (RH - RB - RT);
  const rx = (iso: string) => L + (Number(iso.slice(8, 10)) - 1) * bw + bw / 2;
  const line = (key: 'actual' | 'expected') => totals.map((t, k) => `${k ? 'L' : 'M'}${rx(t.day).toFixed(1)} ${ry(t[key]).toFixed(1)}`).join(' ');
  const gap = end.actual - end.expected;

  return (
    <>
      <svg viewBox={`0 0 ${W} ${H}`} role="img" aria-label={`${monthName(m.month)} ${m.year}, what it made each day against what it should`}>
        <defs>
          <pattern id="hatch-m" width="6" height="6" patternUnits="userSpaceOnUse" patternTransform="rotate(45)"><line x1="0" y1="0" x2="0" y2="6" className="hatch" /></pattern>
          <ShortPattern id="short-m" />
        </defs>
        {[0, top / 2, top].map(v => (
          <g key={v}><line className="grid-l" x1={L} x2={W} y1={yOf(v)} y2={yOf(v)} /><text className="ax" x={L - 8} y={yOf(v) + 3} textAnchor="end">{v}</text></g>
        ))}
        <text className="ax" x={L - 8} y={T - 14} textAnchor="end">kWh</text>
        {longRun && (
          <>
            <rect className="band" x={x0} y={T - 6} width={x1 - x0} height={yOf(0) - T + 6} fill="url(#hatch-m)" />
            <line className="band-l" x1={x0} x2={x1} y1={T - 6} y2={T - 6} />
            <text className="ann" x={x1 - 4} y={T - 12} textAnchor="end">
              {allMonth ? 'Critical all month' : `Critical since ${shortDay(since!)}`} · behind the fleet, not the weather
            </text>
          </>
        )}
        {Array.from({ length: n }, (_, k) => {
          const dayNo = k + 1, cx = L + k * bw + bw / 2, gw = bw * 0.7;
          const label = dayNo % 5 === 0 || dayNo === 1 ? <text className="ax" x={cx} y={H - 8} textAnchor="middle">{dayNo}</text> : null;
          const d = byDay.get(dayNo);
          if (!d) return <g key={dayNo}>{label}</g>;
          const yE = yOf(d.expectedKwh), isBest = best?.day === d.day;
          const tip = d.reported
            ? `${shortDay(d.day)} · ${kwh(d.actualKwh)} of ${kwh(d.expectedKwh)} kWh · ${d.expectedKwh > 0 ? pct(d.actualKwh / d.expectedKwh) : '—'} · ${d.health}`
            : `${shortDay(d.day)} · no readings · should make ${kwh(d.expectedKwh)} kWh`;
          return (
            <g key={dayNo}>
              <g className="col" data-tip={tip}>
                <rect className="hov" x={L + k * bw} y={T - 6} width={bw} height={yOf(0) - T + 6} />
                {d.reported
                  ? <Column cx={cx} gw={gw} yE={yE} yA={yOf(d.actualKwh)} y0={yOf(0)} tone={isBest ? 'best' : toneOf(d)} pattern="short-m" />
                  : (
                    <>
                      <rect className="tgt off" x={cx - gw / 2} y={yE} width={gw} height={yOf(0) - yE} rx="3.5" />
                      <rect className="short" x={cx - gw / 2 + 2.5} y={yE} width={gw - 5} height={yOf(0) - yE} fill="url(#short-m)" />
                      <line className="cap" x1={cx - gw / 2 - 1.5} x2={cx + gw / 2 + 1.5} y1={yE} y2={yE} />
                    </>
                  )}
                {isBest && <text className="ann" x={cx} y={yOf(Math.max(d.actualKwh, d.expectedKwh)) - 8} textAnchor="middle">Best</text>}
                {dayNo === first && !longRun && <text className="tgt-l" x={cx - gw / 2} y={yE - 8}>Target</text>}
              </g>
              {label}
            </g>
          );
        })}
      </svg>
      <div className="p-run">
        <div className="p-run-head">
          <p className="label">Running total</p>
          <p className="p-run-sum">
            <b>{kwh(end.actual)}</b> of {kwh(end.expected)} kWh · <span className={gap < 0 ? 'behind' : 'ahead'}>{gap < 0 ? '−' : '+'}{kwh(Math.abs(gap))} kWh</span> {gap < 0 ? 'behind' : 'ahead'}
          </p>
        </div>
        <svg viewBox={`0 0 ${W} ${RH}`} role="img" aria-label={`Running total: ${kwh(end.actual)} of ${kwh(end.expected)} kWh`}>
          <line className="grid-l" x1={L} x2={W} y1={ry(0)} y2={ry(0)} />
          <path className="r-area" d={`${line('actual')} L${rx(end.day)} ${ry(0)} L${rx(totals[0].day)} ${ry(0)} Z`} />
          <path className="r-exp" d={line('expected')} /><path className="r-act" d={line('actual')} />
          <circle className="r-dot" cx={rx(end.day)} cy={ry(end.actual)} r="4" /><circle className="r-dot-e" cx={rx(end.day)} cy={ry(end.expected)} r="3" />
        </svg>
      </div>
    </>
  );
}

function DaysTable({ days }: { days: readonly SystemDay[] }) {
  return (
    <div className="p-table-wrap">
      <table className="p-table">
        <thead><tr><th scope="col">Day</th><th scope="col">Made (kWh)</th><th scope="col">Should have made (kWh)</th><th scope="col">Of what it should</th><th scope="col">Health</th></tr></thead>
        <tbody>
          {days.map(d => (
            <tr key={d.day}>
              <th scope="row">{shortDay(d.day)}</th>
              <td>{d.reported ? kwh(d.actualKwh) : 'No readings'}</td><td>{kwh(d.expectedKwh)}</td>
              <td>{d.reported && d.expectedKwh > 0 ? pct(d.actualKwh / d.expectedKwh) : '—'}</td><td><HealthChip health={d.health} /></td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

// ---- The year

function YearView({ id, year, onDay, lastEnded }: { id: number; year: number; onDay: string; lastEnded: string }) {
  const query = useQuery({ queryKey: yearKey(id, year), queryFn: ({ signal }) => fetchYear(id, year, signal) });
  return (
    <QueryView query={query} what="this year's production" isEmpty={y => y.days.length === 0}
      empty={<div className="state-inline p-gap">No ended days in {year} while this system was switched on.</div>}>
      {y => <YearBody y={y} onDay={onDay} lastEnded={lastEnded} />}
    </QueryView>
  );
}

type MonthTotal = { month: number; actual: number; expected: number; days: number; partial: boolean };

function YearBody({ y, onDay, lastEnded }: { y: YearProduction; onDay: string; lastEnded: string }) {
  const [table, setTable] = useState(false);
  const months: (MonthTotal | null)[] = y.months.map(m => {
    const days = y.days.filter(d => Number(d.day.slice(5, 7)) === m.month).length;
    return days ? { month: m.month, actual: m.actualKwh, expected: m.expectedKwh, days, partial: days < daysInMonth(y.year, m.month) } : null;
  });
  const shown = months.filter((m): m is MonthTotal => m !== null);
  const bestMonth = shown.reduce<MonthTotal | null>((b, m) => (b === null || m.actual > b.actual ? m : b), null);
  return (
    <>
      <Stats made={y.actualKwh} expected={y.expectedKwh}
        extra={['Best month', bestMonth ? monthName(bestMonth.month) : '—', bestMonth ? `${kwh(bestMonth.actual)} kWh` : '']} />
      <YearCalendar y={y} onDay={onDay} lastEnded={lastEnded} />
      <div className="p-chart p-months">
        <div className="p-chart-head">
          <p className="label">Each month</p>
          {!table && (
            <div className="p-key">
              <span><i className="k-tgt" />Target</span><span><i className="k-short" />Short of it</span>
              <span><i className="k-best" />Best full month</span><span><i className="k-tgt part" />Part of a month</span>
            </div>
          )}
          <TableToggle table={table} onToggle={() => setTable(t => !t)} />
        </div>
        {table ? <MonthsTable months={shown} /> : <YearBars year={y.year} months={months} />}
      </div>
    </>
  );
}

/** Every day of the year as a calendar, weeks from Monday, the months a little apart, each day shaded by its health */
function YearCalendar({ y, onDay, lastEnded }: { y: YearProduction; onDay: string; lastEnded: string }) {
  const c = 13, g = 3, top = 20, left = 30, mg = 5;
  const jan1 = Date.UTC(y.year, 0, 1), offset = (new Date(jan1).getUTCDay() + 6) % 7;
  const byDay = new Map(y.days.map(d => [d.day, d]));
  const cells: ReactNode[] = [], labels: ReactNode[] = [];
  for (let m = 1; m <= 12; m++) {
    for (let dd = 1; dd <= daysInMonth(y.year, m); dd++) {
      const iso = `${y.year}-${String(m).padStart(2, '0')}-${String(dd).padStart(2, '0')}`;
      const idx = Math.round((Date.UTC(y.year, m - 1, dd) - jan1) / 864e5) + offset, col = Math.floor(idx / 7), row = idx % 7;
      const x = left + col * (c + g) + (m - 1) * mg, yy = top + row * (c + g);
      if (dd === 1) labels.push(<text key={`m${m}`} className="ax" x={x} y={top - 7}>{monthName(m).slice(0, 3)}</text>);
      const d = byDay.get(iso);
      if (!d) {
        const before = iso < onDay;
        cells.push(<rect key={iso} className={`cell ${before ? 'pre' : 'c0'}`} x={x} y={yy} width={c} height={c} rx="3"
          data-tip={`${shortDay(iso)} · ${before ? 'before switch-on' : iso > lastEnded ? 'not ended yet' : 'not switched on'}`} />);
        continue;
      }
      cells.push(<rect key={iso} className={`cell ${calendarClass(d)}`} x={x} y={yy} width={c} height={c} rx="3"
        data-tip={`${shortDay(d.day)} · ${d.reported ? `${kwh(d.actualKwh)} of ${kwh(d.expectedKwh)} kWh · ${d.health}` : 'no readings'}`} />);
    }
  }
  const width = left + 54 * (c + g) + 11 * mg, height = top + 7 * (c + g);
  const since = criticalSince(y.days);
  return (
    <div className="p-chart">
      <div className="p-chart-head">
        <p className="label">Every day</p>
        {since && <span className="p-note"><i />Critical since {shortDay(since)}</span>}
      </div>
      <svg className="p-cal" viewBox={`0 0 ${width} ${height}`} role="img" aria-label={`${y.year}, every day shaded by its health`}>
        {labels}
        {['Mon', '', 'Wed', '', 'Fri', '', 'Sun'].map((t, r) => t && <text key={t} className="ax" x="0" y={top + r * (c + g) + 10}>{t}</text>)}
        {cells}
      </svg>
      <div className="p-scale">
        <span>Critical</span><i className="c1" /><i className="c2" /><i className="c3" /><i className="c4" /><span>Excellent</span>
        <span className="sep" /><i className="cx" /><span>No readings</span><i className="pre" /><span>Before switch-on</span>
      </div>
    </div>
  );
}

/** Each month's total against its target; a month has no health of its own, so the bars aren't judged */
function YearBars({ year, months }: { year: number; months: readonly (MonthTotal | null)[] }) {
  const W = 760, H = 210, L = 38, T = 26, B = 26, bw = (W - L) / 12;
  const shown = months.filter((m): m is MonthTotal => m !== null);
  const top = axisTop(Math.max(...shown.map(m => Math.max(m.actual, m.expected)), 100), 200);
  const yOf = (v: number) => H - B - (v / top) * (H - B - T);
  const best = shown.filter(m => !m.partial).reduce<MonthTotal | null>((b, m) => (b === null || m.actual > b.actual ? m : b), null);
  return (
    <svg viewBox={`0 0 ${W} ${H}`} role="img" aria-label={`${year}, each month's total against what it should make`}>
      <defs><ShortPattern id="short-y" /></defs>
      {[0, top / 2, top].map(v => (
        <g key={v}><line className="grid-l" x1={L} x2={W} y1={yOf(v)} y2={yOf(v)} /><text className="ax" x={L - 8} y={yOf(v) + 3} textAnchor="end">{v.toLocaleString('en-US')}</text></g>
      ))}
      <text className="ax" x={L - 8} y={T - 12} textAnchor="end">kWh</text>
      {months.map((m, i) => {
        const cx = L + i * bw + bw / 2, label = <text className="ax" x={cx} y={H - 8} textAnchor="middle">{monthName(i + 1).slice(0, 3)}</text>;
        if (!m) return <g key={i}>{label}</g>;
        const r = m.expected > 0 ? m.actual / m.expected : null;
        return (
          <g key={i}>
            <g className="col" data-tip={`${monthName(m.month)}${m.partial ? ` (${m.days} days)` : ''} · ${kwh(m.actual)} of ${kwh(m.expected)} kWh${r === null ? '' : ` · ${pct(r)}`}`}>
              <rect className="hov" x={L + i * bw} y={T - 4} width={bw} height={yOf(0) - T + 4} />
              <Column cx={cx} gw={bw * 0.5} yE={yOf(m.expected)} yA={yOf(m.actual)} y0={yOf(0)} tone={m === best ? 'best' : 'full'} pattern="short-y" part={m.partial} />
              {r !== null && <text className="pct" x={cx} y={yOf(Math.max(m.expected, m.actual)) - 7} textAnchor="middle">{pct(r)}</text>}
            </g>
            {label}
          </g>
        );
      })}
    </svg>
  );
}

function MonthsTable({ months }: { months: readonly MonthTotal[] }) {
  return (
    <div className="p-table-wrap">
      <table className="p-table">
        <thead><tr><th scope="col">Month</th><th scope="col">Days</th><th scope="col">Made (kWh)</th><th scope="col">Should have made (kWh)</th><th scope="col">Of what it should</th></tr></thead>
        <tbody>
          {months.map(m => (
            <tr key={m.month}>
              <th scope="row">{monthName(m.month)}</th><td>{m.days}</td><td>{kwh(m.actual)}</td><td>{kwh(m.expected)}</td>
              <td>{m.expected > 0 ? pct(m.actual / m.expected) : '—'}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
