import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { useNavigate } from 'react-router-dom';
import { CircleCheck, Sun, X } from 'lucide-react';
import { fetchFleetDay, fetchFleetDays, fleetDayKey, fleetDaysKey, type FleetDay, type Health } from '../api/production';
import { Icon } from '../components/Icon';
import { PageHead } from '../components/PageHead';
import { useCurrentUser } from '../session/session';
import { opensFor } from '../shell/sections';
import { Empty, NotAllowed } from '../states/States';
import { QueryView } from '../states/QueryView';
import { Headline, HealthLegend, HealthRing, LookRow, PaceDial, StateMap, Trend } from './FleetCharts';
import { STATE_NAMES } from './states';
import { TipArea } from './Tip';
import { countsOf, longDay, matches, trendRange, type LookFilter } from './view';

const SHOWN_AT_FIRST = 5;

/**
 * The fleet's day (FR-P2, FR-P5), from the approved design: what the fleet made against what it should have, its pace
 * and its last 30 days in a Night band, its health, where its systems are, and the ones needing a look. A health or a
 * state narrows the list; a row opens that system's month. Health is the API's, judged against the fleet (ADR 15).
 */
export function FleetPage() {
  const me = useCurrentUser();
  const allowed = opensFor(me.role, '/production');
  const query = useQuery({ queryKey: fleetDayKey, queryFn: ({ signal }) => fetchFleetDay(signal), enabled: allowed });

  if (!allowed) return <NotAllowed />;
  return (
    <QueryView
      query={query} what="the dashboard" isEmpty={fleet => fleet.installations === 0}
      empty={<><PageHead title="Production" /><Empty icon={Sun} title="No production yet">Systems appear here from the day after they are switched on.</Empty></>}
    >
      {fleet => <FleetView fleet={fleet} />}
    </QueryView>
  );
}

function FleetView({ fleet }: { fleet: FleetDay }) {
  const navigate = useNavigate();
  const range = trendRange(fleet.day);
  const trend = useQuery({ queryKey: fleetDaysKey(range.from, range.to), queryFn: ({ signal }) => fetchFleetDays(range.from, range.to, signal) });
  const [filter, setFilter] = useState<LookFilter>(null);
  const [focus, setFocus] = useState<Health | null>(null);
  const [all, setAll] = useState(false);
  const counts = countsOf(fleet.counts);

  const pick = (next: NonNullable<LookFilter>) =>
    setFilter(f => (f && f.kind === next.kind && f.value === next.value ? null : next));
  const rows = fleet.worst.filter(w => matches(filter, w));
  const shown = filter || all ? rows : rows.slice(0, SHOWN_AT_FIRST);
  const named = filter ? (filter.kind === 'health' ? filter.value : STATE_NAMES[filter.value] ?? filter.value) : '';
  const open = (id: number) => navigate(`/installations/${id}?month=${fleet.day.slice(0, 7)}`);

  return (
    <TipArea className="p-fleet">
      <PageHead title="Production" />
      <p className="sub-line p-head-sub">
        <span>{longDay(fleet.day)}</span><span aria-hidden="true">·</span><span>the last day that has ended everywhere</span>
        <span aria-hidden="true">·</span><span>{fleet.reporting} of {fleet.installations} systems reported</span>
      </p>

      <div className="p-grid">
        <section className="p-hero" data-theme="night" aria-label="The fleet's day">
          <Headline fleet={fleet} />
          <div><p className="label">The fleet's pace</p><PaceDial pace={fleet.fleetMedianRatio} trend={trend.data?.days} /></div>
          {trend.data ? <Trend days={trend.data.days} />
            : trend.isError ? <div className="p-trend"><p className="label">The last 30 days</p><p>We couldn't load the last 30 days. The rest of the page is up to date.</p></div>
            : <div className="p-trend" aria-busy="true"><p className="label">The last 30 days</p><span className="skel" style={{ height: '8rem', marginTop: '.8rem' }} /></div>}
        </section>
      </div>

      <div className="p-pair">
        <section className="p-card" aria-label="Health">
          <div className="p-card-head"><p className="label">Health</p></div>
          <div className="p-health">
            <HealthRing counts={counts} total={fleet.installations} focus={focus} onFocus={setFocus} filter={filter} onFilter={h => pick({ kind: 'health', value: h })} />
            <HealthLegend counts={counts} filter={filter} onFocus={setFocus} onFilter={h => pick({ kind: 'health', value: h })} />
          </div>
        </section>
        <section className="p-card" aria-label="Where they are">
          <div className="p-card-head"><p className="label">Where they are</p></div>
          <StateMap states={fleet.states} filter={filter} onFilter={s => pick({ kind: 'state', value: s })} />
        </section>
      </div>

      <div className="p-look-head">
        <h2 className="a-heading">Needs a look</h2>
        <p role="status">
          {filter
            ? rows.length ? `${rows.length} ${rows.length === 1 ? 'system' : 'systems'} · ${named}` : `None of the systems listed · ${named}`
            : fleet.worst.length ? `${fleet.worst.length} ${fleet.worst.length === 1 ? 'system wasn\'t' : 'systems weren\'t'} Excellent, worst first` : ''}
        </p>
        {filter && <button className="btn btn-quiet btn-sm" type="button" onClick={() => setFilter(null)}><Icon icon={X} />Show all</button>}
      </div>
      {fleet.worst.length === 0
        ? <div className="state-inline"><Icon icon={CircleCheck} /> Every system that reported was Excellent.</div>
        : (
          <>
            {shown.length > 0 && (
              <div className="p-rows">
                {shown.map(w => <LookRow key={w.installationId} row={w} pace={fleet.fleetMedianRatio} onOpen={() => open(w.installationId)} />)}
              </div>
            )}
            {!filter && !all && rows.length > SHOWN_AT_FIRST && (
              <button className="btn btn-secondary btn-sm p-more" type="button" onClick={() => setAll(true)}>Show all {rows.length}</button>
            )}
          </>
        )}
    </TipArea>
  );
}
