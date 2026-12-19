import { colorOf, opacityOf, solid, typed } from './color-field';

describe('a colour of a design', () => {
  it('is a colour and how opaque it is', () => {
    expect(solid('#D9FF8A80')).toBe('#d9ff8a');
    expect([opacityOf('#D9FF8A'), opacityOf('#D9FF8A80'), opacityOf('#D9FF8A00')]).toEqual([100, 50, 0]);
    expect(colorOf('#d9ff8a', 50)).toBe('#D9FF8A80');
    expect(colorOf('#d9ff8a', 100)).toBe('#D9FF8AFF');
  });

  it('keeps every percent of its opacity', () => {
    for (let opacity = 0; opacity <= 100; opacity++) {
      expect(opacityOf(colorOf('#123456', opacity))).toBe(opacity);
    }
  });

  it('is typed with or without #, and what is none is not taken', () => {
    expect(typed(' 0271f9 ')).toBe('#0271F9');
    expect(typed('#0271f980')).toBe('#0271F980');
    expect([typed('blue'), typed('#12'), typed('#1234567'), typed('')]).toEqual([null, null, null, null]);
  });
});
