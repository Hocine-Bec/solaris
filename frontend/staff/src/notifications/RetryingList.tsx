import { Fragment } from 'react';
import type { UseQueryResult } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { ChevronDown, ChevronUp, Inbox, Mail } from 'lucide-react';
import type { RetryingNotification, RetryingPage } from '../api/notifications';
import { Icon } from '../components/Icon';
import { FormNotice } from '../components/SubmitButton';
import { formatMoment } from '../lib/dates';
import { HELD_BACK, emailName, errorLine, everyLine, toLine, triesLine } from './view';

/**
 * The emails the outbox is still trying after a failed attempt, from the approved design (section 07): shown only when
 * there are any, read-only (the outbox sends them again on its own), newest try first, each with its next try and how
 * often it goes again now. One held back behind an unreachable mail server says so, with no try or error of its own.
 * A row opens like a failed one, with the whole last error.
 */
export function RetryingList({ query, open, onToggle }: {
  query: UseQueryResult<RetryingPage>;
  open: ReadonlySet<string>;
  onToggle: (id: string) => void;
}) {
  if (query.isError) return <div className="page-notice"><FormNotice>We couldn't load the emails still being tried. The page tries again in 30 seconds.</FormNotice></div>;
  const data = query.data;
  if (!data || data.totalCount === 0) return null;

  return (
    <section className="fail-list" aria-labelledby="retrying-title">
      <div className="list-head">
        <h2 className="a-heading" id="retrying-title">Still being tried</h2>
        <span className="count">{data.totalCount}</span>
        <small>Sent again on their own, less often after each failure: after 10 s, 30 s, 1 min… up to every 8 h, for 24 hours.</small>
      </div>
      <div className="table-wrap fail-table">
        <table className="table">
          <caption className="sr">Emails still being tried, newest try first</caption>
          <thead>
            <tr><th scope="col">Email</th><th scope="col">Next try</th><th scope="col">Last error <span className="sr">(opens the details)</span></th></tr>
          </thead>
          <tbody>
            {data.items.map(n => {
              const isOpen = open.has(n.id);
              return (
                <Fragment key={n.id}>
                  <tr
                    className={isOpen ? 'open' : undefined} data-row
                    // A click anywhere on the row, but not on its button, opens it; the keyboard uses the error's button
                    onClick={e => { if (!(e.target as Element).closest('button, a')) onToggle(n.id); }}
                  >
                    <td>
                      <span className="two">
                        <span className="email"><Icon icon={n.type === 'SalesNewLeadAlert' ? Inbox : Mail} />{emailName(n)}</span>
                        <small>{toLine(n)}</small>
                      </span>
                    </td>
                    <td>
                      <span className="two">
                        <span className="num">{formatMoment(n.nextAttemptAt)}</span>
                        <small>{triesLine(n)}</small>
                      </span>
                    </td>
                    <td>
                      <button
                        className="err-toggle" type="button" aria-expanded={isOpen} aria-controls={`trying-${n.id}`}
                        aria-label={`Details: ${errorLine(n)}`} onClick={() => onToggle(n.id)}
                      >
                        <span className="err-line">{errorLine(n)}</span>
                        <Icon icon={isOpen ? ChevronUp : ChevronDown} />
                      </button>
                    </td>
                  </tr>
                  {isOpen && (
                    <tr className="details" id={`trying-${n.id}`}>
                      <td colSpan={3}><Details n={n} /></td>
                    </tr>
                  )}
                </Fragment>
              );
            })}
          </tbody>
        </table>
      </div>
      <ul className="fail-cards" aria-label="Emails still being tried, newest try first">
        {data.items.map(n => (
          <li key={n.id} className="fail-card">
            <b>{emailName(n)}</b>
            <small>{toLine(n)}<br />Next try {formatMoment(n.nextAttemptAt)} · {triesLine(n)}</small>
            <span className="err-line">{errorLine(n)}</span>
          </li>
        ))}
      </ul>
      {data.totalCount > data.items.length && <p className="list-more">The {data.items.length} tried last, of {data.totalCount}.</p>}
    </section>
  );
}

/** The row opened: the whole last error, what it is about, its tries, and when it gives up */
function Details({ n }: { n: RetryingNotification }) {
  return (
    <dl className="why">
      {n.heldBack
        ? <><dt>Why it waits</dt><dd>{HELD_BACK}: another email found it unreachable, and this one goes with the next try.</dd></>
        : <><dt>Last error</dt><dd><code>{n.lastError ?? 'No error was recorded.'}</code></dd></>}
      {n.lead && <><dt>Lead</dt><dd><Link to={`/leads/${n.lead.id}`}>{n.lead.name}</Link>, <span className="num">#{n.lead.id}</span></dd></>}
      {n.installation && <><dt>Installation</dt><dd><Link to={`/installations/${n.installation.id}`}>{n.installation.street}</Link></dd></>}
      {n.lastAttemptAt && n.retryEverySeconds && (
        <><dt>Tries</dt><dd className="num">{n.attempts} so far, the last {formatMoment(n.lastAttemptAt)}; {everyLine(n.retryEverySeconds).toLowerCase()}, less often after each failure (up to every 8 h)</dd></>
      )}
      <dt>Gives up</dt><dd className="num">{formatMoment(n.giveUpAt)}; then it moves to Failed</dd>
      {n.retriedAt
        ? <><dt>Retried</dt><dd>By {n.retriedBy ?? 'an account that no longer exists'}, {formatMoment(n.retriedAt)}. First saved {formatMoment(n.createdAt)}.</dd></>
        : <><dt>Saved</dt><dd className="num">{formatMoment(n.createdAt)}, with the {n.installation ? 'switch-on' : 'lead'}</dd></>}
    </dl>
  );
}
