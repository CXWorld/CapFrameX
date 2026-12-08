import { formatCaptured, formatDuration, formatFrames, formatRange, formatValue } from './analysis-format';

describe('analysis formatting', () => {
  it('writes durations in seconds, and in minutes past ten of them', () => {
    expect(formatDuration(60)).toBe('60.0 s');
    expect(formatDuration(725)).toBe('12 min 05 s');
    expect(formatDuration(NaN)).toBe('—');
  });

  it('writes frame counts with separators', () => {
    expect(formatFrames(8538)).toBe('8,538 frames');
    expect(formatFrames(1)).toBe('1 frame');
  });

  it('writes a range to a tenth of a second', () => {
    expect(formatRange({ start: 5, end: 12.46 })).toBe('5.0–12.5 s');
  });

  it('says today and yesterday where it can', () => {
    const now = new Date(2026, 11, 8, 18, 0);

    expect(formatCaptured(new Date(2026, 11, 8, 16, 10).toISOString(), now)).toBe('today at 16:10');
    expect(formatCaptured(new Date(2026, 11, 7, 21, 14).toISOString(), now)).toBe('yesterday at 21:14');
    expect(formatCaptured(new Date(2026, 10, 20, 9, 5).toISOString(), now)).toBe('20 Nov 2026 at 09:05');
    expect(formatCaptured('not a date', now)).toBe('');
  });

  it('shows a dash for a value the capture does not allow', () => {
    expect(formatValue(142.34)).toBe('142.3');
    expect(formatValue(7.0312, 2)).toBe('7.03');
    expect(formatValue(null)).toBe('—');
    expect(formatValue(undefined)).toBe('—');
  });
});
