import { afterEach, describe, expect, it, vi } from 'vitest';
import { fetchFleetDay, fetchFleetDays, fetchMonth, fetchYear } from './production';

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });
const answer = (response: Response) => vi.fn<typeof fetch>(async () => response);

afterEach(() => { vi.unstubAllGlobals(); });

const counts = [
  { health: 'Excellent', count: 1 }, { health: 'Good', count: 0 }, { health: 'Warning', count: 0 },
  { health: 'Critical', count: 1 }, { health: 'Offline', count: 0 },
];
// The fleet's day as the API returns it (GET /api/production/fleet)
const FLEET = {
  day: '2026-11-27', installations: 2, reporting: 2, fleetMedianRatio: null, actualKwh: 37.1, expectedKwh: 79.6,
  counts, states: [{ state: 'AZ', counts }],
  worst: [{
    installationId: 12, address: { street: '2290 Mesa Verde Dr', city: 'Tucson', state: 'AZ', zipCode: '85701' },
    customerName: 'Liam Garcia', actualKwh: 6.2, expectedKwh: 41.5, ratio: 0.149, health: 'Critical',
  }],
};
const DAY = { day: '2026-11-27', actualKwh: 6.2, expectedKwh: 41.5, reported: true, health: 'Critical' };

describe('the fleet', () => {
  it('reads its day, checked', async () => {
    const fetchMock = answer(json(200, FLEET));
    vi.stubGlobal('fetch', fetchMock);
    await expect(fetchFleetDay()).resolves.toEqual(FLEET);
    expect(fetchMock.mock.calls[0][0]).toBe('/api/production/fleet');
  });

  it('fails as unexpected for a health the app does not know', async () => {
    vi.stubGlobal('fetch', answer(json(200, { ...FLEET, worst: [{ ...FLEET.worst[0], health: 'Unknown' }] })));
    await expect(fetchFleetDay()).rejects.toMatchObject({ kind: 'unexpected' });
  });

  it('asks for its days with both ends', async () => {
    const days = { days: [{ day: '2026-11-27', installations: 2, reporting: 2, fleetMedianRatio: 0.93, needsALook: 1 }] };
    const fetchMock = answer(json(200, days));
    vi.stubGlobal('fetch', fetchMock);
    await expect(fetchFleetDays('2026-10-29', '2026-11-27')).resolves.toEqual(days);
    expect(fetchMock.mock.calls[0][0]).toBe('/api/production/fleet/days?from=2026-10-29&to=2026-11-27');
  });
});

describe('a system', () => {
  it('reads a month and a year at their addresses', async () => {
    const fetchMock = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(json(200, { installationId: 12, year: 2026, month: 11, actualKwh: 6.2, expectedKwh: 41.5, days: [DAY] }))
      .mockResolvedValueOnce(json(200, { installationId: 12, year: 2026, actualKwh: 6.2, expectedKwh: 41.5, months: [{ month: 11, actualKwh: 6.2, expectedKwh: 41.5 }], days: [DAY] }));
    vi.stubGlobal('fetch', fetchMock);
    await expect(fetchMonth(12, 2026, 11)).resolves.toMatchObject({ days: [DAY] });
    await expect(fetchYear(12, 2026)).resolves.toMatchObject({ days: [DAY] });
    expect(fetchMock.mock.calls.map(([url]) => String(url))).toEqual([
      '/api/production/installations/12/years/2026/months/11',
      '/api/production/installations/12/years/2026',
    ]);
  });

  it('gives an installation that is not there as not found', async () => {
    vi.stubGlobal('fetch', answer(json(404, { status: 404, code: 'installation.not_found', detail: 'Installation 9 was not found.' })));
    await expect(fetchYear(9, 2026)).rejects.toMatchObject({ kind: 'notFound' });
  });
});
