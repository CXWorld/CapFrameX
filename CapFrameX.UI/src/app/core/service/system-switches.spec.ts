import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { SystemSwitches, SystemSwitchesDto, describeSwitches } from './system-switches';

describe('describeSwitches', () => {
  it('says what the PC said something about, and nothing else', () => {
    expect(describeSwitches(null)).toEqual([]);
    expect(describeSwitches({ resizableBar: 'Not applicable', hardwareScheduling: null, gameMode: 'Something new', complete: true })).toEqual([
      { name: 'ReBAR', state: 'n/a', title: 'Resizable BAR: not applicable, the graphics are part of the processor' },
    ]);
    expect(
      describeSwitches({ resizableBar: 'Partial', hardwareScheduling: 'Enabled', gameMode: 'Disabled', complete: true }).map(({ name, state }) => `${name} ${state}`),
    ).toEqual(['ReBAR partial', 'HAGS on', 'Game Mode off']);
  });
});

describe('SystemSwitches', () => {
  it('is asked after the start, again while the PC has not said everything, and when the window comes back', () => {
    vi.useFakeTimers();

    try {
      TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
      const http = TestBed.inject(HttpTestingController);
      const system = TestBed.inject(SystemSwitches);
      const answer = (body: SystemSwitchesDto) => http.expectOne('/api/app/system').flush(body);

      window.dispatchEvent(new Event('focus'));
      vi.advanceTimersByTime(SystemSwitches.DelayMs - 1);
      http.expectNone('/api/app/system');

      vi.advanceTimersByTime(1);
      answer({ gameMode: 'Enabled', complete: false });
      expect(system.switches().map(({ name }) => name)).toEqual(['Game Mode']);

      vi.advanceTimersByTime(SystemSwitches.DelayMs);
      answer({ gameMode: 'Enabled', hardwareScheduling: 'Enabled', complete: true });
      vi.advanceTimersByTime(60_000);
      http.expectNone('/api/app/system');

      window.dispatchEvent(new Event('focus'));
      vi.advanceTimersByTime(500);
      answer({ gameMode: 'Disabled', hardwareScheduling: 'Enabled', complete: true });
      expect(system.switches().map(({ state }) => state)).toEqual(['on', 'off']);
    } finally {
      vi.useRealTimers();
    }
  });
});
