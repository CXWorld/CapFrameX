import { niceCeiling } from './bar-list';

describe('the bar scale', () => {
  it('ends at the next round number above the longest bar', () => {
    expect(niceCeiling(181.6)).toBe(200);
    expect(niceCeiling(13.4)).toBe(15);
    expect(niceCeiling(7.03)).toBe(8);
    expect(niceCeiling(512)).toBe(600);
    expect(niceCeiling(0.9)).toBe(1);
  });

  it('keeps a round number as it is', () => {
    expect(niceCeiling(200)).toBe(200);
    expect(niceCeiling(1)).toBe(1);
  });

  it('has no scale without a positive value', () => {
    expect(niceCeiling(0)).toBe(0);
    expect(niceCeiling(-3)).toBe(0);
    expect(niceCeiling(NaN)).toBe(0);
  });
});
