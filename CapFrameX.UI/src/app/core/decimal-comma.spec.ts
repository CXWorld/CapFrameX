import { withDecimalPoint } from './decimal-comma';

/** The typing itself is a browser's (`e2e/settings.spec.ts`). */
describe('withDecimalPoint', () => {
  it('takes one comma for the point it stands for, typed or pasted', () => {
    expect(withDecimalPoint(',')).toBe('.');
    expect(withDecimalPoint('16,7')).toBe('16.7');
    expect(withDecimalPoint(' -0,5 ms')).toBe(' -0.5 ms');
  });

  it('leaves everything else as it is', () => {
    for (const text of ['', '7', '16.7', '1,234,567', '1,234.5', '1.234,5']) {
      expect(withDecimalPoint(text)).toBe(text);
    }
  });
});
