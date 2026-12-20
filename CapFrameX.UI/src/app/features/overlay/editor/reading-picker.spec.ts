import { OverlaySourceDto } from '../../../data-access/overlay-editor-client';
import { noteOf, offered } from './reading-picker';

const source = (name: string, category: string, unit: string, device: string | null = null): OverlaySourceDto => ({
  key: device ? `sensor:${device}/${category}/${name}` : name,
  name,
  unit,
  category,
  device,
  isText: false,
  available: true,
});

const SOURCES = [
  source('Frame rate', 'Frames', 'FPS'),
  source('GPU temperature', 'GPU', '°C'),
  source('GPU load', 'GPU', '%'),
  source('GPU Core', 'Temperatures', '°C', 'RTX 5080'),
  source('GPU Core', 'Clocks', 'MHz', 'RTX 5080'),
  source('CPU Package', 'Temperatures', '°C', 'Ryzen 7'),
];

const found = (search: string, everything = false) => offered(SOURCES, search, everything).map(({ title, sources }) => [title, ...sources.map(({ name }) => name)]);

describe('what a tile can read', () => {
  it('is offered by its meaning first', () => {
    expect(found('')).toEqual([
      ['Frames', 'Frame rate'],
      ['GPU', 'GPU temperature', 'GPU load'],
    ]);
    expect(found('', true).map(([title]) => title)).toEqual(['Frames', 'GPU', 'RTX 5080', 'Ryzen 7']);
  });

  it('says what a sensor measures, or the reading every PC has that the design gets for it', () => {
    const notes = (...sources: OverlaySourceDto[]) => sources.map((source) => noteOf(source, SOURCES));

    expect(notes(SOURCES[0], SOURCES[3], { ...SOURCES[3], meaning: 'GPU temperature' }, { ...SOURCES[3], meaning: null }, { ...SOURCES[0], unit: '' })).toEqual([
      'FPS',
      'Temperatures °C',
      'as GPU temperature, °C',
      'Temperatures °C',
      '',
    ]);
  });

  it('is found by every word, in the sensors of this PC as well', () => {
    expect(found('temp gpu')).toEqual([
      ['GPU', 'GPU temperature'],
      ['RTX 5080', 'GPU Core'],
    ]);
    expect(found('5080 mhz')).toEqual([['RTX 5080', 'GPU Core']]);
    expect(found('flux')).toEqual([]);
  });
});
