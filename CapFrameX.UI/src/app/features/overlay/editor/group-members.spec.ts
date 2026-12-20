import { OverlayEditorTileDto, OverlaySourceDto } from '../../../data-access/overlay-editor-client';
import { rowsOf } from './group-members';

const GROUPS = [{ key: 'role:cpu-loads', name: 'Loads', unit: '%', members: [{ key: 'role:cpu-loads/1', name: 'Core #1 P Thread #1' }] }];
const SENSOR = { key: 'sensor:Ryzen/load/Core #1', name: 'Core #1', available: true } as OverlaySourceDto;

const member = (key: string, name: string, more = {}) => ({ key, name, label: name, shown: true, ...more });
const group = (members: ReturnType<typeof member>[]) => ({ kind: 'group', group: { members } }) as unknown as OverlayEditorTileDto;

describe('the readings of a group', () => {
  const tile = group([member('role:cpu-loads/1', 'No. 1'), member('role:cpu-loads/9', 'No. 9', { shown: false }), member(SENSOR.key, 'CPU Core #1')]);

  it('are called what they are called on this PC, and say whether it has them', () => {
    expect(rowsOf(tile, [SENSOR], GROUPS)).toEqual([
      { index: 0, label: 'No. 1', shown: true, name: 'Core #1 P Thread #1', available: true },
      { index: 1, label: 'No. 9', shown: false, name: 'No. 9', available: false },
      { index: 2, label: 'CPU Core #1', shown: true, name: 'Core #1', available: true },
    ]);
  });

  it('count as there while nobody knows better', () => {
    expect(rowsOf(tile, null, []).every(({ available }) => available)).toBe(true);
    expect(rowsOf(null, null, [])).toEqual([]);
  });
});
