import { fitChips } from './analysis-chips';

describe('fitting the chips into one row', () => {
  const more = () => 30;

  it('shows them all where they fit', () => {
    expect(fitChips([100, 100, 100], 312, more)).toBe(3);
  });

  it('keeps room for the "+n" that stands for the rest', () => {
    // 100 + 6 + 100 = 206; with the third chip the row needs 312, and only 300 are there. Two
    // chips and "+1" need 206 + 6 + 30 = 242.
    expect(fitChips([100, 100, 100], 300, more)).toBe(2);
  });

  it('gives up a chip rather than the "+n"', () => {
    // Two chips and "+1" would need 242; one chip and "+2" need 136.
    expect(fitChips([100, 100, 100], 240, more)).toBe(1);
  });

  it('shows only the "+n" where not even one chip fits beside it', () => {
    expect(fitChips([200, 100], 120, more)).toBe(0);
  });

  it('has nothing to fit without chips', () => {
    expect(fitChips([], 100, more)).toBe(0);
  });
});
