import { byReason } from './import-dialog';

const REASON = 'This PC does not report it.';

describe('what stays empty after an import', () => {
  it('is said once for each reason, in the order of the tiles', () => {
    const missing = [
      { tile: 'LIMIT', reading: 'GPU Power Limit', reason: 'This PC has no such device.' },
      { tile: 'FAN', reading: 'GPU fan', reason: REASON },
      { tile: 'DRIVE', reading: 'Temperature', reason: 'This PC has no such device.' },
    ];

    expect(byReason({ name: '', changed: true, devices: [], groups: [], missing })).toEqual([
      { reason: 'This PC has no such device.', readings: ['LIMIT: GPU Power Limit', 'DRIVE: Temperature'] },
      { reason: REASON, readings: ['FAN: GPU fan'] },
    ]);
  });

  it('names a tile once that is called like its reading, has no label, or is there twice', () => {
    const missing = [
      { tile: 'GPU FAN', reading: 'GPU fan', reason: REASON },
      { tile: '', reading: 'Frame generation', reason: REASON },
      { tile: 'Fan', reading: 'GPU fan', reason: REASON },
      { tile: 'Fan', reading: 'GPU fan', reason: REASON },
    ];

    expect(byReason({ name: '', changed: false, devices: [], groups: [], missing })[0].readings).toEqual(['GPU fan', 'Frame generation', 'Fan: GPU fan']);
  });
});
