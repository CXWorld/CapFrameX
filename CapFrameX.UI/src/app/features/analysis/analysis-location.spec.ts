import { NO_LOCATION, locationParams, readLocation, roundSeconds, sameLocation, sameRange } from './analysis-location';
import { analysisUrl, seriesUrl } from './analysis-requests';

describe('the analysis location', () => {
  it('reads a record, a run counted from one, and a range', () => {
    expect(readLocation({ record: 'abc', run: '2', start: '5', end: '12.5' })).toEqual({
      record: 'abc',
      run: 1,
      range: { start: 5, end: 12.5 },
    });
  });

  it('is nothing in particular without parameters', () => {
    expect(readLocation({})).toEqual(NO_LOCATION);
  });

  it('drops what a hand-edited link gets wrong rather than guessing', () => {
    expect(readLocation({ record: ' ', run: '0', start: '9', end: '3' })).toEqual(NO_LOCATION);
    expect(readLocation({ record: 'abc', run: '1.5' }).run).toBeNull();
    expect(readLocation({ record: 'abc', run: '-1' }).run).toBeNull();
    expect(readLocation({ record: 'abc', start: 'x', end: '4' }).range).toBeNull();
    expect(readLocation({ record: 'abc', start: '-2', end: '4' }).range).toBeNull();
    expect(readLocation({ record: 'abc', start: '2' }).range).toBeNull();
  });

  it('writes the run as people count it and the range to the millisecond', () => {
    expect(locationParams({ record: 'abc', run: 0, range: { start: 1.23456, end: 9.87654 } })).toEqual({
      record: 'abc',
      run: 1,
      start: 1.235,
      end: 9.877,
    });
  });

  it('writes null for what is not set, which removes the parameter', () => {
    expect(locationParams(NO_LOCATION)).toEqual({ record: null, run: null, start: null, end: null });
  });

  it('survives the round trip through the URL', () => {
    const location = { record: 'abc', run: 2, range: { start: 4.5, end: 30.25 } };
    const params = Object.fromEntries(Object.entries(locationParams(location)).map(([key, value]) => [key, String(value)]));

    expect(sameLocation(readLocation(params), location)).toBe(true);
  });

  it('compares ranges to the millisecond the URL keeps', () => {
    expect(sameRange({ start: 1.0001, end: 2 }, { start: 1, end: 2.0004 })).toBe(true);
    expect(sameRange({ start: 1.002, end: 2 }, { start: 1, end: 2 })).toBe(false);
    expect(sameRange(null, null)).toBe(true);
    expect(sameRange(null, { start: 1, end: 2 })).toBe(false);
    expect(roundSeconds(12.34567)).toBe(12.346);
  });
});

describe('the analysis requests', () => {
  it('ask for the whole record when nothing is chosen', () => {
    expect(analysisUrl('abc', { run: null, range: null })).toBe('/api/records/abc/analysis');
  });

  it('name the run, the range and the metrics', () => {
    expect(analysisUrl('abc', { run: 1, range: { start: 2, end: 8.5 }, metrics: ['average', 'p95'] })).toBe(
      '/api/records/abc/analysis?run=1&start=2&end=8.5&metrics=average,p95',
    );
  });

  it('ask for the whole run of a series, whatever the range', () => {
    expect(seriesUrl('abc', null, ['frametimes', 'movingaverage'])).toBe('/api/records/abc/series?kinds=frametimes,movingaverage');
    expect(seriesUrl('abc', 2, ['fps'])).toBe('/api/records/abc/series?run=2&kinds=fps');
  });
});
