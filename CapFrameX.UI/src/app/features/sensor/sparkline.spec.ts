import { sparkPaths, sparkRange } from './sparkline';

/** Where a path's points lie across the drawing. */
function xs(line: string): number[] {
  return [...line.matchAll(/[ML](-?[\d.]+),/g)].map((match) => Number(match[1]));
}

function ys(line: string): number[] {
  return [...line.matchAll(/,(-?[\d.]+)/g)].map((match) => Number(match[1]));
}

const seconds = (count: number) => Array.from({ length: count }, (_, index) => index * 1000);

describe('sparkPaths', () => {
  const range = (low: number, high: number) => sparkRange('load', low, high);

  it('lies on the window: the newest at the right edge, a short history part of the way along', () => {
    const short = sparkPaths(seconds(31), new Array(31).fill(50), 120, range)!;

    expect(xs(short.line).at(0)).toBe(120);
    expect(xs(short.line).at(-1)).toBe(160);

    // One reading more moves the line by one second and does not press it together.
    const longer = sparkPaths(seconds(32), new Array(32).fill(50), 120, range)!;

    expect(xs(longer.line).at(0)).toBeCloseTo(120 - 160 / 120, 1);
    expect(xs(longer.line).at(-1)).toBe(160);
  });

  it('leaves out what gave no reading and what is older than the window', () => {
    const paths = sparkPaths(seconds(41), seconds(41).map((time) => (time === 39_000 ? null : 10)), 30, range)!;

    expect(xs(paths.line)).toHaveLength(30);
    expect(xs(paths.line).at(0)).toBe(0);
    expect(sparkPaths([0, 1000], [null, 5], 30, range)).toBeNull();
    expect(sparkPaths([], [], 30, range)).toBeNull();
  });

  it('draws a temperature that changes by a degree as good as flat, and a full load at the top', () => {
    const warm = sparkPaths([0, 1000], [47, 48], 30, (low, high) => sparkRange('temperature', low, high))!;
    const [before, after] = ys(warm.line);

    expect(Math.abs(before - after)).toBeLessThan(1);
    expect(ys(sparkPaths([0, 1000], [0, 100], 30, range)!.line)).toEqual([20, 2]);
  });
});
