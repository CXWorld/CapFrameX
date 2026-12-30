import { AxisRange, RangeOptions, roundRange, steadyRange } from './steady-range';

const DEGREES: RangeOptions = { minimumSpan: 20 };
const WATTS: RangeOptions = { minimumSpan: 5, zeroBased: true };

describe('roundRange', () => {
  it('ends on numbers an axis can be read by, with room over and under the lines', () => {
    expect(roundRange(45, 60, DEGREES)).toEqual([40, 65]);
    expect(roundRange(38, 91, DEGREES)).toEqual([20, 100]);
    expect(roundRange(1.6, 10.8, WATTS)).toEqual([0, 15]);
    expect(roundRange(80, 412, WATTS)).toEqual([0, 500]);
  });

  it('does not make a mountain of one degree, nor of a tenth of a watt', () => {
    expect(roundRange(47, 48, DEGREES)).toEqual([35, 60]);
    expect(roundRange(47, 47, DEGREES)).toEqual([35, 60]);
    expect(roundRange(0, 0.3, WATTS)).toEqual([0, 5]);
    expect(roundRange(0, 0, WATTS)).toEqual([0, 5]);
  });

  it('goes below zero where the readings do', () => {
    const [low, high] = roundRange(-12, 40, WATTS);

    expect(low).toBeLessThan(-12);
    expect(high).toBeGreaterThan(40);
  });
});

describe('steadyRange', () => {
  /** The axes a chart has while its values run between these ends, one draw after the other. */
  const follow = (ends: readonly [number, number][], options: RangeOptions) => {
    const ranges: AxisRange[] = [];

    for (const [minimum, maximum] of ends) {
      ranges.push(steadyRange(ranges.at(-1) ?? null, minimum, maximum, options));
    }

    return ranges;
  };

  it('stays while the values fit, though a peak comes and goes', () => {
    const ranges = follow([[46, 49], [46, 58], [47, 59], [46, 52], [45, 49]], DEGREES);

    expect(new Set(ranges.map((range) => range.join())).size).toBe(1);
  });

  it('grows at once when a value does not fit', () => {
    expect(follow([[2, 9], [2, 40]], WATTS)).toEqual([[0, 10], [0, 50]]);
  });

  it('shrinks only when half of it would do', () => {
    expect(follow([[50, 400], [50, 260], [50, 180]], WATTS)).toEqual([[0, 500], [0, 500], [0, 200]]);
  });
});
