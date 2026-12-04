import { describe, expect, it } from 'vitest';
import type { FailedNotification } from '../api/notifications';
import { HELD_BACK, emailName, errorLine, everyLine, oneLine, stillFailed, toLine, triesLine } from './view';

const welcome: FailedNotification = {
  id: 'a', type: 'LeadWelcome', to: { name: 'Maya Brooks', address: 'maya.brooks@example.com' }, lead: { id: 128, name: 'Maya Brooks' }, installation: null,
  createdAt: '2026-11-14T08:51:00Z', lastAttemptAt: '2026-11-15T08:51:00Z', attempts: 14, lastError: null, retriedAt: null, retriedBy: null,
};
const alert: FailedNotification = { ...welcome, id: 'b', type: 'SalesNewLeadAlert', to: { name: 'Solaris', address: 'sales@solaris.example' } };

describe('the rows', () => {
  it('names each email and to whom it goes, the alert by the lead it is about', () => {
    expect([emailName(welcome), toLine(welcome)]).toEqual(['Welcome email', 'To Maya Brooks, maya.brooks@example.com']);
    expect([emailName(alert), toLine(alert)]).toEqual(['New lead alert', 'To the office, about Maya Brooks']);
  });

  it("names a switch-on email, to the installation's customer", () => {
    const switchOn: FailedNotification = {
      ...welcome, id: 'c', type: 'InstallationActivated', to: { name: 'Grace Kim', address: 'grace.kim@example.com' },
      lead: null, installation: { id: 35, street: '61 Pecan St' },
    };
    expect([emailName(switchOn), toLine(switchOn)]).toEqual(['Switch-on email', 'To Grace Kim, grace.kim@example.com']);
  });

  it('puts the error on one line', () => {
    expect(oneLine('Failed to refresh Gmail access token: {\n  "error": "invalid_grant"\n}'))
      .toBe('Failed to refresh Gmail access token: { "error": "invalid_grant" }');
    expect(oneLine(null)).toBe('No error was recorded.');
  });

  it('counts the failed emails still waiting: the total, less those retried from the screen', () => {
    expect(stillFailed(23, [welcome, alert], new Set(['a']))).toBe(22);
    expect(stillFailed(23, [welcome, alert], new Set(['a', 'not shown']))).toBe(22);
  });

  it('says how often an email still being tried goes again, by the step of the schedule it is at', () => {
    expect([10, 30, 60, 300, 1800, 3600, 28800].map(everyLine)).toEqual([
      'Every 10 s now', 'Every 30 s now', 'Every 1 min now', 'Every 5 min now', 'Every 30 min now', 'Every 1 h now', 'Every 8 h now',
    ]);
  });

  it('says, for an email still being tried, how often and how many times; for one held back, that it has had no try', () => {
    expect(triesLine({ heldBack: false, retryEverySeconds: 300, attempts: 5 })).toBe('Every 5 min now · 5 tries so far');
    expect(triesLine({ heldBack: false, retryEverySeconds: 10, attempts: 1 })).toBe('Every 10 s now · 1 try so far');
    expect(triesLine({ heldBack: true, retryEverySeconds: null, attempts: 0 })).toBe('No try of its own yet');
    expect(errorLine({ heldBack: false, lastError: 'Down.\n  For now.' })).toBe('Down. For now.');
    expect(errorLine({ heldBack: true, lastError: null })).toBe(HELD_BACK);
  });
});
