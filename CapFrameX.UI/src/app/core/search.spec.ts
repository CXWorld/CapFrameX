import { hasWords } from './search';

describe('hasWords', () => {
  it('finds every word on its own, in whatever order and case', () => {
    expect(hasWords('CPU Package Temperature', 'cpu temp')).toBe(true);
    expect(hasWords('CPU Package Temperature', '  TEMP   cpu ')).toBe(true);
    expect(hasWords('CPU Package Temperature', 'gpu temp')).toBe(false);
  });

  it('asks for nothing where nothing is typed', () => {
    expect(hasWords('anything', '')).toBe(true);
    expect(hasWords('', '   ')).toBe(true);
  });
});
