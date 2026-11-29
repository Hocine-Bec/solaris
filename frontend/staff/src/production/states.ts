/** The states' names, for the map's tooltips and the list that replaces it on a phone */
export const STATE_NAMES: Record<string, string> = {
  AK: 'Alaska', AL: 'Alabama', AR: 'Arkansas', AZ: 'Arizona', CA: 'California', CO: 'Colorado', CT: 'Connecticut', DC: 'District of Columbia',
  DE: 'Delaware', FL: 'Florida', GA: 'Georgia', HI: 'Hawaii', IA: 'Iowa', ID: 'Idaho', IL: 'Illinois', IN: 'Indiana', KS: 'Kansas',
  KY: 'Kentucky', LA: 'Louisiana', MA: 'Massachusetts', MD: 'Maryland', ME: 'Maine', MI: 'Michigan', MN: 'Minnesota', MO: 'Missouri',
  MS: 'Mississippi', MT: 'Montana', NC: 'North Carolina', ND: 'North Dakota', NE: 'Nebraska', NH: 'New Hampshire', NJ: 'New Jersey',
  NM: 'New Mexico', NV: 'Nevada', NY: 'New York', OH: 'Ohio', OK: 'Oklahoma', OR: 'Oregon', PA: 'Pennsylvania', RI: 'Rhode Island',
  SC: 'South Carolina', SD: 'South Dakota', TN: 'Tennessee', TX: 'Texas', UT: 'Utah', VA: 'Virginia', VT: 'Vermont', WA: 'Washington',
  WI: 'Wisconsin', WV: 'West Virginia', WY: 'Wyoming',
};

/** The map as a grid of tiles, one per state, roughly where it lies: [code, row, column] */
export const STATE_GRID: readonly (readonly [string, number, number])[] =
  ('AK00 ME010 WI15 VT19 NH110 WA20 ID21 MT22 ND23 MN24 IL25 MI26 NY28 MA29 OR30 NV31 WY32 SD33 IA34 IN35 OH36 PA37 NJ38 CT39 '
    + 'RI310 CA40 UT41 CO42 NE43 MO44 KY45 WV46 VA47 MD48 DE49 AZ51 NM52 KS53 AR54 TN55 NC56 SC57 DC58 OK63 LA64 MS65 AL66 GA67 '
    + 'HI70 TX73 FL78').split(' ').map(t => [t.slice(0, 2), Number(t[2]), Number(t.slice(3))] as const);
