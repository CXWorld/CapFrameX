import { nextTiles } from './metric-store';

describe('choosing the metric of a tile', () => {
  const row = ['average', 'p95', 'onePercentLowAverage', 'zerodotOnePercentLowAverage', 'adaptiveStd'];

  it('puts the metric on the tile', () => {
    expect(nextTiles(row, 1, 'p1')).toEqual(['average', 'p1', 'onePercentLowAverage', 'zerodotOnePercentLowAverage', 'adaptiveStd']);
  });

  it('swaps a metric that is already on another tile, so none shows twice', () => {
    expect(nextTiles(row, 1, 'average')).toEqual(['p95', 'average', 'onePercentLowAverage', 'zerodotOnePercentLowAverage', 'adaptiveStd']);
  });

  it('changes nothing for the metric the tile already shows, or a tile that is not there', () => {
    expect(nextTiles(row, 0, 'average')).toBeNull();
    expect(nextTiles(row, 7, 'p1')).toBeNull();
    expect(nextTiles(row, -1, 'p1')).toBeNull();
  });
});
