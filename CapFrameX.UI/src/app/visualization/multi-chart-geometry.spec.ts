import { domainOfAll, foldColumns, wrapLegend } from './multi-chart-geometry';

const PLOT = { left: 0, top: 0, width: 10, height: 100, xMin: 0, xMax: 10, yMin: 0, yMax: 100 };

describe('multi chart', () => {
  it('spans every curve, from the first x of any to the last of any', () => {
    expect(
      domainOfAll([
        { x: Float64Array.from([2, 3, 9]) },
        { x: Float64Array.from([0.5, 4]) },
      ]),
    ).toEqual({ start: 0.5, end: 9 });
    expect(domainOfAll([{ x: new Float64Array(0) }])).toBeNull();
  });

  it('folds the points of a pixel column into one span from their lowest to their highest value', () => {
    // Four points in the column at x = 1, three in the one at x = 2; y grows downwards on a canvas.
    const x = [1.0, 1.1, 1.2, 1.3, 2.0, 2.1, 2.2];
    const y = [50, 80, 20, 60, 60, 60, 60];
    const columns = Array.from(foldColumns(x, y, 0, x.length - 1, PLOT));

    expect(columns).toHaveLength(6);
    expect(columns.slice(0, 3)).toEqual([1, 20, 60]);

    // The flat column starts where the one before ended, so the two touch.
    expect(columns.slice(3)).toEqual([2, 40, 0]);
  });

  it('keeps a spike as tall as it is, however many frames share its column', () => {
    const x = Float64Array.from({ length: 1000 }, (_, index) => 5 + index / 2000);
    const y = Float64Array.from({ length: 1000 }, (_, index) => (index === 500 ? 95 : 10));

    const columns = Array.from(foldColumns(x, y, 0, x.length - 1, PLOT));

    expect(columns).toEqual([5, 5, 85]);
  });

  it('draws no more columns than the plot has pixels', () => {
    const x = Float64Array.from({ length: 100_000 }, (_, index) => index / 10_000);
    const y = Float64Array.from({ length: 100_000 }, (_, index) => index % 100);

    expect(foldColumns(x, y, 0, x.length - 1, PLOT).length / 3).toBeLessThanOrEqual(PLOT.width + 1);
  });

  it('lays a legend out in rows, an entry going to the next row when it no longer fits', () => {
    // 40 + 10 + 40 fills a row of 90; the third entry would need 140.
    expect(wrapLegend([40, 40, 40, 40], 90, 10)).toEqual([
      [0, 1],
      [2, 3],
    ]);
    expect(wrapLegend([40, 40], 200, 10)).toEqual([[0, 1]]);
    expect(wrapLegend([], 200, 10)).toEqual([]);
  });

  it('gives an entry wider than a row a row of its own instead of dropping it', () => {
    expect(wrapLegend([30, 300, 30], 100, 10)).toEqual([[0], [1], [2]]);
  });
});
