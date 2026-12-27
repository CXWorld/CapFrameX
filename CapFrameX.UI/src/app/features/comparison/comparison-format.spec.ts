import { formatVariance, varianceRange } from './comparison-format';

describe('the variances', () => {
  it('are named by what they cover, the last one without an end', () => {
    expect(varianceRange({ fromMs: 0, toMs: 2 })).toBe('< 2 ms');
    expect(varianceRange({ fromMs: 8, toMs: 12 })).toBe('8–12 ms');
    expect(varianceRange({ fromMs: 12, toMs: null })).toBe('> 12 ms');
    expect(varianceRange({ fromMs: 12 })).toBe('> 12 ms');
  });

  it('keep the hundredth of a percent the service rounds to', () => {
    expect(formatVariance(0.05)).toBe('0.05 %');
    expect(formatVariance(100)).toBe('100.00 %');
  });
});
