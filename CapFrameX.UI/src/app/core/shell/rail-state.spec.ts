import { provideZonelessChangeDetection } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';

import { Capabilities } from '../service/capabilities';
import { AppSettings } from '../settings/app-settings';
import { NOT_OFFERED, RailState, WAITING_FOR_SERVICE } from './rail-state';
import { FakeCapabilities, FakeSettings } from './shell-testing';

describe('RailState', () => {
  let capabilities: FakeCapabilities;
  let rail: RailState;
  let router: Router;

  beforeEach(() => {
    capabilities = new FakeCapabilities();

    TestBed.configureTestingModule({
      providers: [
        provideZonelessChangeDetection(),
        provideRouter([{ path: '**', children: [] }]),
        { provide: Capabilities, useValue: capabilities },
        { provide: AppSettings, useValue: new FakeSettings() },
      ],
    });

    rail = TestBed.inject(RailState);
    router = TestBed.inject(Router);
  });

  function entry(path: string) {
    return rail.entries().find((candidate) => candidate.item.path === path)!;
  }

  it('waits for the service before it opens a view that needs a capability', () => {
    expect(entry('/capture').available).toBe(false);
    expect(entry('/capture').reason).toBe(WAITING_FOR_SERVICE);

    // A view that needs nothing but the service is there from the start.
    expect(entry('/analysis').available).toBe(true);
    expect(entry('/analysis').reason).toBeNull();
  });

  it('follows the capabilities, with the service reason where it gave one', () => {
    capabilities.answer([
      { id: 'capture', name: 'Capture', state: 'available', scope: 'service' },
      { id: 'telemetry', name: 'Telemetry', state: 'unavailable', scope: 'service', reason: 'PawnIO is not installed.' },
      { id: 'overlay', name: 'Overlay', state: 'unavailable', scope: 'service', reason: 'No overlay here.' },
    ]);

    expect(entry('/capture').available).toBe(true);
    expect(entry('/capture').reason).toBeNull();

    expect(entry('/sensor').available).toBe(false);
    expect(entry('/sensor').reason).toBe('PawnIO is not installed.');

    // The designs, their previews and the options are there without an overlay; the view says why there is none.
    expect(entry('/overlay').available).toBe(true);

    capabilities.answer([{ id: 'telemetry', name: 'Telemetry', state: 'planned', scope: 'service' }]);
    expect(entry('/sensor').available).toBe(false);
    expect(entry('/sensor').reason).toBe('Not available yet.');
  });

  it('does not assume a capability the service never named', () => {
    capabilities.answer([]);

    expect(entry('/capture').available).toBe(false);
    expect(entry('/capture').reason).toBe(NOT_OFFERED);
  });

  it('numbers the entries for Ctrl+1 to Ctrl+9 and opens the one asked for', async () => {
    expect(rail.entries().map((candidate) => candidate.position)).toEqual([1, 2, 3, 4, 5, 6, 7, 8, 9]);

    expect(rail.open(2)).toBe(true);
    await new Promise((resolve) => setTimeout(resolve, 0));
    expect(router.url).toBe('/analysis');
    expect(rail.active()?.item.path).toBe('/analysis');
  });

  it('opens nothing for an entry that is not available or a place without one', () => {
    expect(rail.open(1)).toBe(false);
    expect(rail.open(12)).toBe(false);
  });
});
