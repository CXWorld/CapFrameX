import { REFRESH_RATES, placeMarks } from './x-marks';

describe('placeMarks', () => {
  const place = (right: number, scale = 10) => placeMarks(REFRESH_RATES, (x) => x * scale, { left: 0, right }, () => 30, 4);

  it('marks the frame time of each refresh rate, with a label where there is room for it', () => {
    // 240, 144 and 120 Hz at 42, 69 and 83 px: the first two have no room for 38 px before the next line.
    expect(place(400).map(({ at, label }) => [Math.round(at), label])).toEqual([
      [42, null],
      [69, null],
      [83, null],
      [111, '90 Hz'],
      [167, '60 Hz'],
      [333, '30 Hz'],
    ]);
    expect(place(400 * 4, 40).every(({ label }) => label !== null)).toBe(true);
  });

  it('leaves out what is not on screen, and a label that would reach the edge', () => {
    expect(place(180).map(({ label }) => label)).toEqual([null, null, null, '90 Hz', null]);
    expect(placeMarks(REFRESH_RATES, (x) => x * 10 - 300, { left: 0, right: 100 }, () => 30, 4).map(({ label }) => label)).toEqual(['30 Hz']);
  });
});
