import { ComponentFixture, TestBed } from '@angular/core/testing';

import { RecordSummaryDto } from '../../data-access/contracts';
import { RecordCard } from './record-card';

const RECORD: RecordSummaryDto = {
  id: 'record-1',
  name: 'CapFrameX-Cyberpunk2077.exe-2026-11-20T161000.json',
  gameName: 'Cyberpunk 2077',
  processName: null,
  createdAt: new Date(Date.UTC(2026, 10, 20, 16, 10)).toISOString(),
  durationSeconds: 60,
  runCount: 1,
  frameCount: 8538,
  sparkline: [7, 7.2, 6.9, 26.6, 7.1],
  processor: 'Core Ultra 9 285K',
  gpu: 'GeForce RTX 5090',
  hasPcLatency: true,
  hasDisplayChange: true,
  averageFps: 142.3,
  p1Fps: 99.6,
  p99Fps: 177.9,
} as RecordSummaryDto;

describe('RecordCard', () => {
  async function render(record: Partial<RecordSummaryDto> = {}, selected = false): Promise<ComponentFixture<RecordCard>> {
    const fixture = TestBed.createComponent(RecordCard);
    fixture.componentRef.setInput('record', { ...RECORD, ...record });
    fixture.componentRef.setInput('selected', selected);
    await fixture.whenStable();

    return fixture;
  }

  it('names the game, not the file, and keeps the file as its tooltip', async () => {
    const card: HTMLElement = (await render()).nativeElement;

    expect(card.querySelector('.title')?.textContent).toBe('Cyberpunk 2077');
    expect(card.getAttribute('title')).toBe(RECORD.name);
    expect(card.getAttribute('data-record-id')).toBe('record-1');
  });

  it('falls back to the file where no game was recorded', async () => {
    const card: HTMLElement = (await render({ gameName: null })).nativeElement;

    expect(card.querySelector('.title')?.textContent).toBe(RECORD.name);
  });

  it('shows the average without decimals, and the length of the capture', async () => {
    const card: HTMLElement = (await render()).nativeElement;

    expect(card.querySelector('.value')?.textContent?.replace(/\s+/g, '')).toBe('142fps');
    expect(card.querySelector('.meta')?.textContent).toContain('60 s');
  });

  it('is an option of the list that says whether it is selected', async () => {
    const plain: HTMLElement = (await render()).nativeElement;
    const chosen: HTMLElement = (await render({}, true)).nativeElement;

    expect(plain.getAttribute('role')).toBe('option');
    expect(plain.getAttribute('aria-selected')).toBe('false');
    expect(chosen.getAttribute('aria-selected')).toBe('true');
    expect(chosen.classList).toContain('selected');
  });

  it('draws the sparkline only where there is a shape to draw, and no average it does not have', async () => {
    const card: HTMLElement = (await render({ sparkline: [7], averageFps: null })).nativeElement;

    expect(card.querySelector('cx-sparkline')).toBeNull();
    expect(card.querySelector('.value')?.textContent?.trim()).toBe('');
  });
});
