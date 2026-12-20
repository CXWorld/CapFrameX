import { OverlaySourceDto } from '../../../data-access/overlay-editor-client';
import { matching, paletteOf } from './tile-palette';

const source = (key: string, name: string, unit: string, category: string, more: Partial<OverlaySourceDto> = {}): OverlaySourceDto => ({
  key,
  name,
  unit,
  category,
  device: null,
  isText: false,
  available: true,
  ...more,
});

const SOURCES = [
  source('fpsCurrent', 'Frame rate', 'FPS', 'Frames'),
  source('gpuLoad', 'GPU load', '%', 'GPU', { available: false }),
  source('gpuName', 'GPU name', '', 'GPU', { isText: true }),
  source('cpuLoad', 'CPU load', '%', 'CPU'),
  source('sensor:1', 'GPU Core', 'MHz', 'Clocks', { device: 'RTX 5080' }),
  source('sensor:2', 'CPU Total', '%', 'Load', { device: 'Core i5', meaning: 'cpuLoad' }),
];
const GROUPS = [{ key: 'role:cpu-loads', name: 'CPU core / thread loads', unit: '%', members: [{ key: 'role:cpu-loads/1', name: 'Core #1' }] }];

const PALETTE = paletteOf(SOURCES, GROUPS);
const found = (search: string) => matching(PALETTE, search).map(({ title, items }) => [title, ...items.map(({ name }) => name)]);

describe('the palette', () => {
  it('has the tiles first, then what they can read', () => {
    expect(PALETTE.map(({ title }) => title)).toEqual(['Tiles', 'Ready-made', 'All cores in one tile', 'Frames', 'GPU', 'CPU', 'RTX 5080', 'Core i5']);
    expect(PALETTE[2].items[0]).toMatchObject({ name: 'Core / thread loads', note: '1 × %', tile: { kind: 'group', key: 'role:cpu-loads' } });
    expect(PALETTE[4].items.map(({ available, reading }) => [available, reading])).toEqual([
      [false, 'number'],
      [true, 'text'],
    ]);
    expect(paletteOf([], []).map(({ title }) => title)).toEqual(['Tiles', 'Ready-made']);
  });

  it('gives a bar and a gauge a share to show that this PC has', () => {
    const bar = (palette: typeof PALETTE) => palette[0].items.find(({ id }) => id === 'bar')!.tile;

    expect(bar(PALETTE)).toEqual({ kind: 'bar', key: 'cpuLoad' });
    expect(bar(paletteOf([source('gpuLoad', 'GPU load', '%', 'GPU')], []))).toEqual({ kind: 'bar', key: 'gpuLoad' });
    expect(bar(paletteOf([], []))).toEqual({ kind: 'bar' });
  });

  it('says which reading a sensor becomes, and finds it by what it measures all the same', () => {
    expect(PALETTE[6].items.map(({ name, note }) => [name, note])).toEqual([['GPU Core', 'Clocks MHz']]);
    expect(PALETTE[7].items.map(({ name, note, tile }) => [name, note, tile.key])).toEqual([['CPU Total', 'as CPU load, %', 'sensor:2']]);
    expect(found('load i5')).toEqual([['Core i5', 'CPU Total']]);
    expect(found('cpu load')).toEqual([
      ['CPU', 'CPU load'],
      ['Core i5', 'CPU Total'],
    ]);
  });

  it('is searched by every word', () => {
    expect(found('gpu')).toEqual([
      ['GPU', 'GPU load', 'GPU name'],
      ['RTX 5080', 'GPU Core'],
    ]);
    expect(found('5080 mhz')).toEqual([['RTX 5080', 'GPU Core']]);
    expect(found('ryzen 7')).toEqual([['Ready-made', 'Ryzen 7']]);
    expect(found('nothing')).toEqual([]);
  });
});
