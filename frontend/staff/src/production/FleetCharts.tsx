import { CircleCheck, CircleX, Gauge, TriangleAlert, WifiOff, type LucideIcon } from 'lucide-react';
import { HEALTHS, type FleetDay, type FleetTrendDay, type Health, type WorstPerformer } from '../api/production';
import { Icon } from '../components/Icon';
import { STATE_GRID, STATE_NAMES } from './states';
import { averagePace, countsOf, HEALTH_LINE, kwh, lowDayNote, paceAgainstAverage, pct, shortDay, worstOf, type Counts, type LookFilter } from './view';

/*
 * The fleet dashboard's pieces (FR-P2, FR-P5), from the approved design: hand-drawn SVG in the brand's tokens. Every
 * number drawn is in the words or a tooltip too.
 */

const TONE: Record<Health, [string, LucideIcon]> = {
  Excellent: ['tone-positive', CircleCheck],
  Good: ['tone-info', Gauge],
  Warning: ['tone-warning', TriangleAlert],
  Critical: ['tone-negative', CircleX],
  Offline: ['tone-neutral', WifiOff],
};

export function HealthChip({ health }: { health: Health }) {
  const [tone, icon] = TONE[health];
  return <span className={`chip ${tone}`}><Icon icon={icon} />{health}</span>;
}

/** What the fleet made against what it should have: the band's headline */
export function Headline({ fleet }: { fleet: FleetDay }) {
  const share = fleet.expectedKwh > 0 ? fleet.actualKwh / fleet.expectedKwh : 0;
  return (
    <div>
      <p className="label">The fleet made</p>
      <p className="p-big">{(fleet.actualKwh / 1000).toFixed(2)}<small>MWh</small></p>
      <p className="p-sub"><b>{pct(share)}</b> of the {(fleet.expectedKwh / 1000).toFixed(2)} MWh it should have, from {fleet.reporting} of {fleet.installations} systems</p>
      <div className="p-meter" role="img" aria-label={`${pct(share)} of what it should`}><i style={{ width: `${Math.min(share, 1) * 100}%` }} /></div>
    </div>
  );
}

const LO = 0.4;
const HI = 1.2;

/** The fleet's pace on a dial from 40% to 120%, the sun at the day's pace, and how it compares with the 30 days' */
export function PaceDial({ pace, trend }: { pace: number | null; trend: readonly FleetTrendDay[] | undefined }) {
  const cx = 150, cy = 140, R = 108, a0 = Math.PI * 1.12, a1 = -Math.PI * 0.12;
  const ang = (p: number) => a0 + ((Math.min(Math.max(p, LO), HI) - LO) / (HI - LO)) * (a1 - a0);
  const pt = (p: number, r = R): [number, number] => { const a = ang(p); return [cx + r * Math.cos(a), cy - r * Math.sin(a)]; };
  const arc = (p0: number, p1: number) => {
    const [x0, y0] = pt(p0), [x1, y1] = pt(p1), large = Math.abs(ang(p1) - ang(p0)) > Math.PI ? 1 : 0;
    return `M${x0.toFixed(1)} ${y0.toFixed(1)} A${R} ${R} 0 ${large} 1 ${x1.toFixed(1)} ${y1.toFixed(1)}`;
  };
  const ticks = Array.from({ length: 17 }, (_, i) => LO + i * 0.05).map(p => {
    const major = Math.round(p * 100) % 20 === 0, [x0, y0] = pt(p, R + 12), [x1, y1] = pt(p, R + (major ? 20 : 16)), [lx, ly] = pt(p, R + 31);
    return (
      <g key={p}>
        <line className={major ? 'tk-maj' : 'tk'} x1={x0.toFixed(1)} y1={y0.toFixed(1)} x2={x1.toFixed(1)} y2={y1.toFixed(1)} />
        {major && <text className="tick-l" x={lx.toFixed(1)} y={(ly + 3).toFixed(1)} textAnchor="middle">{pct(p)}</text>}
      </g>
    );
  });
  const defs = (
    <defs><linearGradient id="pace-g" x1="0" x2="1" y1="0" y2="0"><stop offset="0" stopColor="var(--color-sun-deep)" /><stop offset="1" stopColor="var(--color-sun)" /></linearGradient></defs>
  );
  if (pace === null) {
    return (
      <div className="p-pace">
        <svg viewBox="0 0 300 200" aria-hidden="true">{defs}<path className="arc-track" d={arc(LO, HI)} />{ticks}</svg>
        <div className="p-pace-in"><b className="p-pace-n" style={{ color: 'var(--faint)' }}>—</b><span>no pace</span></div>
        <p>Fewer than 10 systems reported, too few to set a pace. Each was judged against what it should make alone.</p>
      </div>
    );
  }
  const average = trend ? averagePace(trend) : null;
  const [sx, sy] = pt(pace);
  return (
    <div className="p-pace">
      <svg viewBox="0 0 300 200" role="img" aria-label={`The fleet's pace: ${pct(pace)}${average !== null ? `; its 30-day average: ${pct(average)}` : ''}`}>
        {defs}
        <path className="arc-track" d={arc(LO, HI)} /><path className="arc-fill" d={arc(LO, pace)} />{ticks}
        <g data-tip={`The middle system made ${pct(pace)} of what it should`}>
          {Array.from({ length: 8 }, (_, i) => {
            const a = (i * Math.PI) / 4;
            return <line key={i} className="ray" x1={(sx + 13 * Math.cos(a)).toFixed(1)} y1={(sy + 13 * Math.sin(a)).toFixed(1)} x2={(sx + 18 * Math.cos(a)).toFixed(1)} y2={(sy + 18 * Math.sin(a)).toFixed(1)} />;
          })}
          <circle className="sun" cx={sx.toFixed(1)} cy={sy.toFixed(1)} r="9" />
        </g>
      </svg>
      <div className="p-pace-in"><b className="p-pace-n">{pct(pace)}</b><span>of what it should</span></div>
      {average !== null && <p className="p-pace-vs">{paceAgainstAverage(pace, average)}</p>}
      <p>What the middle system made. Health is measured against it, so nobody is marked down for the weather.</p>
    </div>
  );
}

/** The fleet's pace each day, and how many systems needed a look, over the last 30 days */
export function Trend({ days }: { days: readonly FleetTrendDay[] }) {
  const W = 520, H = 200, L = 30, T = 14, B = 44, lo = 0.4, hi = 1.05, n = days.length, step = n > 1 ? (W - L) / (n - 1) : 0;
  const x = (i: number) => L + i * step;
  const y = (v: number) => T + ((hi - Math.min(Math.max(v, lo), hi)) / (hi - lo)) * (H - T - B);
  // The line breaks over a day with no pace (under ten reporting)
  const runs: [number, number][][] = [];
  days.forEach((d, i) => {
    if (d.fleetMedianRatio === null) return;
    const p: [number, number] = [x(i), y(d.fleetMedianRatio)];
    if (i > 0 && days[i - 1].fleetMedianRatio !== null && runs.length) runs[runs.length - 1].push(p);
    else runs.push([p]);
  });
  const path = (pts: [number, number][]) => pts.map((p, i) => `${i ? 'L' : 'M'}${p[0].toFixed(1)} ${p[1].toFixed(1)}`).join(' ');
  const maxLook = Math.max(...days.map(d => d.needsALook), 1);
  const note = lowDayNote(days);
  const last = n - 1;
  const lastPace = days[last]?.fleetMedianRatio ?? null;
  const ticks = (n > 21 ? [0, 10, 20, last] : n > 1 ? [0, last] : [0]);
  return (
    <div className="p-trend">
      <p className="label">The last {n} days</p>
      {n === 0 ? <p>No days to show yet.</p> : (
        <svg viewBox={`0 0 ${W} ${H}`} role="img" aria-label={`The fleet's pace over the last ${n} days`}>
          {[0.6, 0.8, 1].map(v => (
            <g key={v}><line className="grid-l" x1={L} x2={W} y1={y(v)} y2={y(v)} /><text className="ax" x={L - 5} y={y(v) + 3} textAnchor="end">{pct(v)}</text></g>
          ))}
          {runs.filter(r => r.length > 1).map((r, k) => (
            <path key={`a${k}`} className="area" d={`${path(r)} L${r[r.length - 1][0]} ${y(lo)} L${r[0][0]} ${y(lo)} Z`} />
          ))}
          {days.map((d, i) => (
            <rect key={d.day} className="cnt" x={x(i) - 2} y={H - 22 - (d.needsALook / maxLook) * 16} width="4" height={(d.needsALook / maxLook) * 16} rx="1" />
          ))}
          {runs.map((r, k) => <path key={`l${k}`} className="ln" d={path(r)} />)}
          {note && (() => {
            // Beside the point, or above it when it sits low, so the note stays clear of the counts' bars
            const px = x(note.index), py = y(days[note.index].fleetMedianRatio!), low = py > H - B - 28;
            const right = px < W - 90, tx = right ? px + 9 : px - 9, anchor = right ? 'start' : 'end';
            const ty = low ? py - 22 : py + 4;
            return (
              <>
                <circle className="pt-low" cx={px} cy={py} r="4" />
                <text className="ann" x={tx} y={ty} textAnchor={anchor}>{shortDay(days[note.index].day)} · {pct(days[note.index].fleetMedianRatio!)}</text>
                {note.weather && <text className="ann" x={tx} y={ty + 12} textAnchor={anchor} style={{ fill: 'var(--muted)' }}>the weather</text>}
              </>
            );
          })()}
          {lastPace !== null && <circle className="pt" cx={x(last)} cy={y(lastPace)} r="4.5" />}
          {ticks.map(i => (
            <text key={i} className="ax" x={x(i)} y={H - 6} textAnchor={i === last && i !== 0 ? 'end' : i ? 'middle' : 'start'}>{shortDay(days[i].day)}</text>
          ))}
          {days.map((d, i) => (
            <rect key={`h${d.day}`} className="hit" x={x(i) - step / 2} y="0" width={Math.max(step, 8)} height={H - B}
              data-tip={`${shortDay(d.day)} · ${d.fleetMedianRatio === null ? 'no pace' : `pace ${pct(d.fleetMedianRatio)}`} · ${d.needsALook} needed a look`} />
          ))}
        </svg>
      )}
      <p>The line is the fleet's pace each day; the small bars, how many systems needed a look. When the pace falls for everyone, the count doesn't: that's the weather, not a fault.</p>
    </div>
  );
}

/** The health ring: a segment per health; hovering one, or its row, puts that health in the centre */
export function HealthRing({ counts, total, focus, onFocus, filter, onFilter }: {
  counts: Counts; total: number; focus: Health | null; onFocus: (h: Health | null) => void; filter: LookFilter; onFilter: (h: Health) => void;
}) {
  const r = 76, c = 2 * Math.PI * r, shown = HEALTHS.filter(h => counts[h]), gap = shown.length > 1 ? 4 : 0;
  const healthy = counts.Excellent + counts.Good;
  const picked = filter?.kind === 'health' ? filter.value : null;
  // Each segment starts where the ones before it end
  const starts = shown.map((_, k) => shown.slice(0, k).reduce((a, h) => a + (counts[h] / total) * c, 0));
  return (
    <div className="p-ring">
      <svg viewBox="0 0 200 200" role="img" aria-label={`${healthy} of ${total} systems Excellent or Good`}>
        <circle className="inner" r="62" cx="100" cy="100" />
        {[0, 1, 2, 3].map(i => { const a = (i * Math.PI) / 2; return <line key={i} className="qt" x1={100 + 92 * Math.cos(a)} y1={100 + 92 * Math.sin(a)} x2={100 + 97 * Math.cos(a)} y2={100 + 97 * Math.sin(a)} />; })}
        <circle className="track" r={r} cx="100" cy="100" />
        {shown.map((h, k) => {
          const len = (counts[h] / total) * c, offset = -starts[k];
          return (
            <circle key={h} className={`seg c-${h}${picked === h ? ' on' : ''}`} r={r} cx="100" cy="100"
              strokeDasharray={`${Math.max(len - gap, 1.5)} ${c}`} strokeDashoffset={offset} style={{ opacity: picked && picked !== h ? 0.25 : 1 }}
              data-tip={`${h}: ${counts[h]} of ${total} (${pct(counts[h] / total)})`}
              onPointerEnter={() => onFocus(h)} onPointerLeave={() => onFocus(null)} onClick={() => onFilter(h)} />
          );
        })}
      </svg>
      <div className="p-ring-c">
        {focus ? (
          <><b style={{ color: `var(${{ Excellent: '--positive', Good: '--info', Warning: '--warning', Critical: '--negative', Offline: '--muted' }[focus]})` }}>{counts[focus]}</b>
            <span>{focus}<br />{pct(counts[focus] / total)} of the fleet</span></>
        ) : (
          <><b>{pct(healthy / total)}</b><span>{healthy} of {total}<br />Excellent or Good</span></>
        )}
      </div>
    </div>
  );
}

export function HealthLegend({ counts, filter, onFocus, onFilter }: {
  counts: Counts; filter: LookFilter; onFocus: (h: Health | null) => void; onFilter: (h: Health) => void;
}) {
  const total = HEALTHS.reduce((a, h) => a + counts[h], 0);
  return (
    <div className="p-legend">
      {HEALTHS.map(h => (
        <button key={h} type="button" className={`c-${h}`} aria-pressed={filter?.kind === 'health' && filter.value === h} disabled={!counts[h]}
          onPointerEnter={() => onFocus(h)} onPointerLeave={() => onFocus(null)} onFocus={() => onFocus(h)} onBlur={() => onFocus(null)} onClick={() => onFilter(h)}>
          <i className="sw2" /><span>{h}<small>{HEALTH_LINE[h]}</small></span><b>{counts[h]}</b>
          <em className="share"><i style={{ width: `${total ? (counts[h] / total) * 100 : 0}%` }} /></em>
        </button>
      ))}
    </div>
  );
}

/** Where the systems are: a tile per state in its worst system's colour; on a phone, a list of the states with systems */
export function StateMap({ states, filter, onFilter }: { states: FleetDay['states']; filter: LookFilter; onFilter: (state: string) => void }) {
  const byState = new Map(states.map(s => [s.state, countsOf(s.counts)]));
  const summary = (counts: Counts) => HEALTHS.filter(h => counts[h]).map(h => `${counts[h]} ${h}`).join(', ');
  const total = (counts: Counts) => HEALTHS.reduce((a, h) => a + counts[h], 0);
  const pressed = (code: string) => filter?.kind === 'state' && filter.value === code;
  return (
    <div className="p-map-wrap">
      <div className="p-map" role="group" aria-label="Systems by state">
        {STATE_GRID.map(([code, row, col]) => {
          const counts = byState.get(code);
          const style = { gridRow: row + 1, gridColumn: col + 1 };
          if (!counts) return <span key={code} className="p-tile" style={style} aria-hidden="true">{code}</span>;
          const n = total(counts);
          return (
            <button key={code} type="button" className={`p-tile has c-${worstOf(counts)}`} style={style} aria-pressed={pressed(code)}
              aria-label={`${STATE_NAMES[code] ?? code}: ${n} system${n === 1 ? '' : 's'}, ${summary(counts)}`}
              data-tip={`${STATE_NAMES[code] ?? code} · ${n} system${n === 1 ? '' : 's'} · ${summary(counts)}`} onClick={() => onFilter(code)}>
              {code}<b>{n}</b>
            </button>
          );
        })}
      </div>
      <ul className="p-map-list" aria-label="Systems by state">
        {states.map(s => {
          const counts = countsOf(s.counts), n = total(counts);
          return (
            <li key={s.state}>
              <button type="button" className={`c-${worstOf(counts)}`} aria-pressed={pressed(s.state)} onClick={() => onFilter(s.state)}>
                <i /><span>{STATE_NAMES[s.state] ?? s.state}<small>{summary(counts)}</small></span><b>{n}</b>
              </button>
            </li>
          );
        })}
      </ul>
      <div className="p-map-side">
        <p>Each state's tile takes the colour of its <b>worst</b> system, so a problem shows even in a state that is mostly fine. Click a state to see only its systems below.</p>
        <div className="k">
          {HEALTHS.map(h => <span key={h} className={`c-${h}`}><i />{h === 'Offline' ? 'One is Offline' : h === 'Excellent' ? 'All Excellent' : `Worst is ${h}`}</span>)}
          <span><i className="none" />No systems</span>
        </div>
      </div>
    </div>
  );
}

/** One system needing a look: what it made against what it should, the fleet's pace marked on the same strip */
export function LookRow({ row, pace, onOpen }: { row: WorstPerformer; pace: number | null; onOpen: () => void }) {
  const fleetAt = pace === null ? null : Math.min(pace, 1) * 100;
  return (
    <button type="button" className={`p-row c-${row.health}`} onClick={onOpen}>
      <span className="who"><b>{row.address.street}</b><small>{row.address.city}, {row.address.state} · {row.customerName}</small></span>
      <span className="p-strip" data-tip={row.ratio === null ? 'Nothing heard' : `Made ${pct(row.ratio)} of what it should${pace === null ? '' : ` · the fleet made ${pct(pace)}`}`}>
        {row.ratio === null ? <span className="none">No readings that day</span> : <><span className="tr" /><span className="fl" style={{ width: `${Math.min(row.ratio, 1) * 100}%` }} /></>}
        {fleetAt !== null && <><span className="fleet" style={{ left: `${fleetAt}%` }} /><span className="fleet-l" style={{ left: `${fleetAt}%` }}>Fleet {pct(pace!)}</span></>}
      </span>
      <span className="p-made"><b>{kwh(row.actualKwh)}</b> of {kwh(row.expectedKwh)} kWh</span>
      <span><HealthChip health={row.health} /></span>
    </button>
  );
}
