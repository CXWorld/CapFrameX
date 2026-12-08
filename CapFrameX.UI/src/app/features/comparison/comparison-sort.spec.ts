import { difference, formatPercent, formatValue } from './comparison-format';
import { DEFAULT_SORT, Sortable, isSortKey, sortEntries } from './comparison-sort';

function entry(order: number, values: (number | null)[], comment = '', game = 'Cyberpunk 2077'): Sortable & { name: string } {
  return { order, values, comment, cpu: '', gpu: '', game, name: comment || `#${order}` };
}

const names = (entries: { name: string }[]) => entries.map((candidate) => candidate.name);

describe('comparison order', () => {
  const entries = [
    entry(0, [77.1, 42.6], '6P + 0E'),
    entry(1, [104.8, 77.8], '8P + 16E'),
    entry(2, [103.1, 71.7], '8P + 8E'),
    entry(3, [null, null], 'gone'),
  ];

  it('opens with the highest first metric first, and a capture without it last', () => {
    expect(names(sortEntries(entries, DEFAULT_SORT))).toEqual(['8P + 16E', '8P + 8E', '6P + 0E', 'gone']);
  });

  it('puts a capture without the value last in either direction', () => {
    expect(names(sortEntries(entries, { ...DEFAULT_SORT, descending: false }))).toEqual(['6P + 0E', '8P + 8E', '8P + 16E', 'gone']);
  });

  it('sorts by the second metric', () => {
    expect(names(sortEntries(entries, { ...DEFAULT_SORT, key: 'metric-2' }))).toEqual(['8P + 16E', '8P + 8E', '6P + 0E', 'gone']);
  });

  it('compares labels with their numbers as numbers, as 1.x does', () => {
    expect(names(sortEntries(entries, { key: 'comment', descending: false, grouped: false }))).toEqual([
      '6P + 0E',
      '8P + 8E',
      '8P + 16E',
      'gone',
    ]);
  });

  it('keeps the order chosen in either direction', () => {
    expect(names(sortEntries(entries, { key: 'chosen', descending: true, grouped: false }))).toEqual([
      '6P + 0E',
      '8P + 16E',
      '8P + 8E',
      'gone',
    ]);
  });

  it('keeps the captures of a game together, the games A to Z', () => {
    const mixed = [entry(0, [100], 'a', 'Doom'), entry(1, [300], 'b', 'Counter-Strike 2'), entry(2, [200], 'c', 'Doom')];

    expect(names(sortEntries(mixed, { ...DEFAULT_SORT, grouped: true }))).toEqual(['b', 'c', 'a']);
  });

  it('keeps the order chosen where two captures cannot be told apart', () => {
    const equal = [entry(0, [100], 'first'), entry(1, [100], 'second')];

    expect(names(sortEntries(equal, DEFAULT_SORT))).toEqual(['first', 'second']);
  });

  it('knows its orders by name', () => {
    expect(isSortKey('metric-3')).toBe(true);
    expect(isSortKey('metric-4')).toBe(false);
  });
});

describe('comparison formatting', () => {
  it('writes the difference to the baseline in percent, with a real minus', () => {
    expect(difference(103.1, 104.8, 'average')).toMatchObject({ text: '−1.6 %', tone: 'bad' });
    expect(difference(110, 100, 'p1')).toMatchObject({ text: '+10.0 %', tone: 'good' });
    expect(difference(100.01, 100, 'p1')).toMatchObject({ text: '±0.0 %', tone: 'even' });
  });

  it('reads a spread the other way round: less is better', () => {
    expect(difference(0.5, 0.6, 'adaptiveStd')?.tone).toBe('good');
  });

  it('says nothing where a value or the baseline is missing', () => {
    expect(difference(null, 100, 'average')).toBeNull();
    expect(difference(100, 0, 'average')).toBeNull();
  });

  it('writes values to a tenth, and a dash for none', () => {
    expect(formatValue(104.84)).toBe('104.8');
    expect(formatValue(null)).toBe('—');
    expect(formatPercent(0.25)).toBe('0.3 %');
  });
});
