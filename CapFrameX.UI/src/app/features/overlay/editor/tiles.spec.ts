import { Frame, OverlayEditorTileDto } from '../../../data-access/overlay-editor-client';
import { around, containersOf, firstLevel, hit, originOf, parentOf, shown, tileAt, tileName, tilesOf, wayTo } from './tiles';

const frame = (x: number, y: number, width: number, height: number): Frame => ({ x, y, width, height });

function tile(path: string, kind: string, at: Frame, more: Partial<OverlayEditorTileDto> = {}): OverlayEditorTileDto {
  return { path, kind, frame: at, bounds: at, locked: false, fixedHeight: false, fields: {}, editable: [], reading: null, secondReading: null, colors: [], picture: null, group: null, chart: null, children: [], ...more };
}

/** A container at 10, 20 with a padding of 5, and in it a container with one tile. */
const NESTED = [
  tile('0', 'container', frame(10, 20, 200, 100), {
    fields: { label: 'Box' },
    children: [
      tile('0/0', 'container', frame(0, 0, 100, 50), {
        bounds: frame(15, 25, 100, 50),
        children: [tile('0/0/0', 'metric', frame(4, 6, 50, 20), { bounds: frame(19, 31, 50, 20) })],
      }),
      tile('0/1', 'text', frame(20, 10, 100, 50), { bounds: frame(35, 35, 100, 50) }),
    ],
  }),
];

describe('tiles of a design', () => {
  it('are found by their paths', () => {
    expect(tileAt(NESTED, '0/0/0')?.kind).toBe('metric');
    expect(tileAt(NESTED, '0/7')).toBeNull();
    expect(tileAt(NESTED, '1/0')).toBeNull();
    expect(tileAt(NESTED, '')).toBeNull();
    expect(tilesOf(NESTED, '').length).toBe(1);
    expect(tilesOf(NESTED, '0').length).toBe(2);
    expect(tilesOf(NESTED, '5')).toEqual([]);
    expect(wayTo(NESTED, '0/0').map(({ path }) => path)).toEqual(['0', '0/0']);
    expect([parentOf('0/1/2'), parentOf('3')]).toEqual(['0/1', '']);
  });

  it('are edited where there is something to arrange', () => {
    // One container holds all: inside it, but not inside one of its several tiles.
    expect(firstLevel(NESTED)).toBe('0');
    expect(firstLevel([...NESTED, tile('1', 'metric', frame(0, 0, 1, 1))])).toBe('');
    expect(firstLevel([{ ...NESTED[0], locked: true }])).toBe('');
    expect(firstLevel([tile('0', 'container', frame(0, 0, 10, 10))])).toBe('');
  });

  it('lie where their container has its inner edge', () => {
    expect(originOf(NESTED, '', 5)).toEqual({ x: 0, y: 0 });
    expect(originOf(NESTED, '0', 5)).toEqual({ x: 15, y: 25 });

    // A padding of its own counts, and an empty container has an inside too.
    expect(originOf([tile('0', 'container', frame(10, 20, 50, 50), { fields: { padding: 0 } })], '0', 5)).toEqual({ x: 10, y: 20 });
  });

  it('are hit from the top', () => {
    const tiles = tilesOf(NESTED, '0');

    expect(hit(tiles, 40, 40)?.path).toBe('0/1');
    expect(hit(tiles, 16, 26)?.path).toBe('0/0');
    expect(hit(tiles, 300, 40)).toBeNull();
  });

  it('are moved together in the box around them, and go into any container', () => {
    expect(around([frame(20, 10, 100, 50), frame(4, 30, 50, 60)])).toEqual(frame(4, 10, 116, 80));
    expect(containersOf(NESTED).map(({ tile: { path }, depth }) => [path, depth])).toEqual([
      ['0', 1],
      ['0/0', 2],
    ]);
  });

  it('are called by what they say, read or are', () => {
    const named = (kind: string, fields: Record<string, unknown>, reading = '') =>
      tileName(tile('0', kind, frame(0, 0, 1, 1), { fields, reading: reading ? { key: String(fields['key']), name: reading } : null }));

    expect(named('text', { text: ' 1% LOW ', label: 'Metric' })).toBe('1% LOW');
    expect(named('metric', { label: 'GPU', key: 'gpuLoad' }, 'GPU load')).toBe('GPU');
    expect(named('metric', { label: 'gpuLoad', key: 'gpuLoad' }, 'GPU load')).toBe('GPU load');
    expect(named('gauge', { label: '', key: 'sensor:abc' }, 'GPU Core')).toBe('GPU Core');
    expect(named('bar', { label: null, key: '' })).toBe('Bar');
    expect(named('container', { label: '' })).toBe('Container');
    expect(named('unheardOf', {})).toBe('unheardOf');
    expect(shown(397.62162162162167)).toBe(397.62);
  });
});
