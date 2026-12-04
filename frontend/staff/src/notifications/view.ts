import type { FailedNotification, RetryingNotification } from '../api/notifications';

/** What both lists show of an email: which one, to whom, about what */
type Addressed = Pick<FailedNotification, 'type' | 'to' | 'lead'>;

/** "Welcome email", "New lead alert", "Switch-on email": the email, in the office's words */
export const emailName = (n: Addressed) =>
  ({ LeadWelcome: 'Welcome email', SalesNewLeadAlert: 'New lead alert', InstallationActivated: 'Switch-on email' })[n.type];

/** To whom: the person and their address, or for the alert, the office and the lead it is about */
export const toLine = (n: Addressed) =>
  n.type === 'SalesNewLeadAlert' ? `To the office, about ${n.lead?.name ?? 'a lead'}` : `To ${n.to.name}, ${n.to.address}`;

/** The error on one line, for the row: its line breaks and runs of spaces as single spaces */
export const oneLine = (error: string | null) => (error ?? 'No error was recorded.').replace(/\s+/g, ' ').trim();

/** The failed emails still waiting on the screen: the total, less those retried from it */
export const stillFailed = (totalCount: number, shown: readonly FailedNotification[], retried: ReadonlySet<string>) =>
  totalCount - shown.filter(n => retried.has(n.id)).length;

/** How often an email still being tried goes again now: "Every 10 s now", "Every 5 min now", "Every 8 h now" */
export const everyLine = (seconds: number) => {
  if (seconds < 60) return `Every ${seconds} s now`;
  if (seconds < 3600) return `Every ${Math.round(seconds / 60)} min now`;
  return `Every ${Math.round(seconds / 3600)} h now`;
};

export const HELD_BACK = "Held back: the mail server couldn't be reached";

/** Under the next try: how often it goes again now and its tries; for one held back, that it hasn't had one */
export const triesLine = (n: Pick<RetryingNotification, 'heldBack' | 'retryEverySeconds' | 'attempts'>) =>
  n.heldBack || !n.retryEverySeconds
    ? 'No try of its own yet'
    : `${everyLine(n.retryEverySeconds)} · ${n.attempts === 1 ? '1 try so far' : `${n.attempts} tries so far`}`;

/** The error column of an email still being tried: its last error on one line, or why one held back waits */
export const errorLine = (n: Pick<RetryingNotification, 'heldBack' | 'lastError'>) => (n.heldBack ? HELD_BACK : oneLine(n.lastError));
