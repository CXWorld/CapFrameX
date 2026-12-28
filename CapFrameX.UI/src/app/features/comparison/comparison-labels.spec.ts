import { RecordDetailDto, RecordSummaryDto } from '../../data-access/contracts';
import { DEFAULT_LABEL, contextValue, distinctNames, formatDateTime, isLabelContext, labelOf } from './comparison-labels';

const SUMMARY: RecordSummaryDto = {
  id: 'r1',
  name: 'Cyberpunk2077-2026-10-26.json',
  gameName: 'Cyberpunk 2077',
  createdAt: '2026-10-26T18:18:00Z',
  durationSeconds: 60,
  runCount: 1,
  frameCount: 6291,
  sparkline: [],
  processor: 'Core Ultra 9 285K',
  gpu: 'Radeon RX 7900 XTX',
  hasPcLatency: false,
  hasDisplayChange: false,
  comment: '8P + 16E',
};

const DETAIL: RecordDetailDto = {
  summary: SUMMARY,
  info: {
    gameName: 'Cyberpunk 2077',
    comment: '8P  +  16E ',
    processor: 'Core Ultra 9 285K',
    gpu: 'Radeon RX 7900 XTX',
    systemRam: '48 GB DDR5-8200',
    gpuDriverVersion: '25.11.1',
    apiInfo: 'D3D12',
  },
  runs: [],
  chips: [],
  source: { indexVersion: 2 },
};

describe('distinctNames', () => {
  const capture = (label: string, game: string, createdAt: string) => ({ label, game, createdAt });
  const first = '2026-10-26T18:18:05Z';

  it('leaves a label alone that no other capture has', () => {
    expect(distinctNames([capture('8P + 16E', 'A', first), capture('8P + 0E', 'A', first)])).toEqual(['8P + 16E', '8P + 0E']);
  });

  it('adds the game where that tells them apart, and the time where it does not', () => {
    expect(distinctNames([capture('stock', 'A', first), capture('stock', 'B', first), capture('oc', 'A', first)])).toEqual(['stock · A', 'stock · B', 'oc']);

    const later = '2026-10-27T18:18:05Z';
    expect(distinctNames([capture('stock', 'A', first), capture('stock', 'A', later)])).toEqual([
      `stock · ${formatDateTime(first)}`,
      `stock · ${formatDateTime(later)}`,
    ]);
  });

  it('says the game of every capture where only one of the games is there twice', () => {
    const later = '2026-10-27T18:18:05Z';
    expect(distinctNames([capture('stock', 'A', first), capture('stock', 'B', first), capture('stock', 'A', later)])).toEqual([
      `stock · A · ${formatDateTime(first)}`,
      'stock · B',
      `stock · A · ${formatDateTime(later)}`,
    ]);
    expect(distinctNames([capture('stock', 'A', first), capture('stock', 'B', first), capture('stock', 'A', first)])).toEqual(['stock · A · 1', 'stock · B', 'stock · A · 2']);
  });

  it('goes down to the second within a minute, and counts where even that is the same', () => {
    const names = distinctNames([capture('stock', 'A', first), capture('stock', 'A', '2026-10-26T18:18:40Z')]);
    expect(names[0]).toMatch(/^stock · \d\d:18:05$/);
    expect(names[1]).toMatch(/^stock · \d\d:18:40$/);

    expect(distinctNames([capture('stock', 'A', first), capture('oc', 'A', first), capture('stock', 'A', first)])).toEqual(['stock · 1', 'oc', 'stock · 2']);
  });
});

describe('comparison labels', () => {
  it('reads every fact 1.x can name a capture by, from the detail where it has it', () => {
    expect(contextValue('cpu', SUMMARY, DETAIL)).toBe('Core Ultra 9 285K');
    expect(contextValue('gpu', SUMMARY, DETAIL)).toBe('Radeon RX 7900 XTX');
    expect(contextValue('ram', SUMMARY, DETAIL)).toBe('48 GB DDR5-8200');
    expect(contextValue('driver', SUMMARY, DETAIL)).toBe('25.11.1');
    expect(contextValue('api', SUMMARY, DETAIL)).toBe('D3D12');
    expect(contextValue('game', SUMMARY, DETAIL)).toBe('Cyberpunk 2077');
    // White space as typed is not part of the name.
    expect(contextValue('comment', SUMMARY, DETAIL)).toBe('8P + 16E');
    expect(contextValue('none', SUMMARY, DETAIL)).toBe('');
  });

  it('names a capture by the summary while its detail is still on its way', () => {
    expect(labelOf(SUMMARY, null, DEFAULT_LABEL)).toBe('8P + 16E');
    expect(contextValue('ram', SUMMARY, null)).toBe('');
  });

  it('joins two facts, and does not repeat one', () => {
    expect(labelOf(SUMMARY, DETAIL, { first: 'comment', second: 'gpu' })).toBe('8P + 16E · Radeon RX 7900 XTX');
    expect(labelOf(SUMMARY, DETAIL, { first: 'gpu', second: 'gpu' })).toBe('Radeon RX 7900 XTX');
  });

  it('falls back to when the capture was taken where neither fact says anything', () => {
    const plain = { ...SUMMARY, comment: null };

    expect(labelOf(plain, null, DEFAULT_LABEL)).toBe(formatDateTime(plain.createdAt));
    expect(labelOf(plain, null, { first: 'ram', second: 'none' })).toMatch(/^26 Oct 2026, \d\d:18$/);
  });

  it('takes a name typed for the comparison over every fact', () => {
    expect(labelOf(SUMMARY, DETAIL, DEFAULT_LABEL, '  All cores ')).toBe('All cores');
    expect(labelOf(SUMMARY, DETAIL, DEFAULT_LABEL, '   ')).toBe('8P + 16E');
  });

  it('knows its contexts by name, for what a saved set brings back', () => {
    expect(isLabelContext('driver')).toBe(true);
    expect(isLabelContext('Driver')).toBe(false);
    expect(isLabelContext(null)).toBe(false);
  });
});
