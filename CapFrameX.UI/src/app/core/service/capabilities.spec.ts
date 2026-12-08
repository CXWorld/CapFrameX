import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { TestBed } from '@angular/core/testing';

import { Capabilities } from './capabilities';

describe('Capabilities', () => {
  let capabilities: Capabilities;
  let http: HttpTestingController;

  /** Lets the resource send its request, or take an answer in. */
  async function settle(): Promise<void> {
    await TestBed.tick();
    await new Promise((resolve) => setTimeout(resolve, 0));
    await TestBed.tick();
  }

  /** The status light asks `/api/health` on a timer of its own; it is not what is tested here. */
  function answerHealth(status: 'Healthy' | 'Unhealthy'): void {
    for (const request of http.match((candidate) => candidate.url === '/api/health')) {
      request.flush({ status });
    }
  }

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting()],
    });

    capabilities = TestBed.inject(Capabilities);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    answerHealth('Healthy');
    TestBed.resetTestingModule();
  });

  it('counts nothing as available before the service answered', async () => {
    await settle();

    expect(capabilities.known()).toBe(false);
    expect(capabilities.available('capture')).toBe(false);
    expect(capabilities.reason('capture')).toBeNull();

    http.expectOne((candidate) => candidate.url === '/api/capabilities').flush({
      platform: 'windows',
      osDescription: '',
      processArchitecture: 'X64',
      capabilities: [],
    });
  });

  it('says what can be used, and the reason where something cannot', async () => {
    await settle();

    http.expectOne((candidate) => candidate.url === '/api/capabilities').flush({
      platform: 'linux',
      osDescription: '',
      processArchitecture: 'X64',
      capabilities: [
        { id: 'capture', name: 'Capture', state: 'available', scope: 'service' },
        { id: 'pmd', name: 'PMD', state: 'unavailable', scope: 'service', reason: 'No device connected' },
        { id: 'overlay', name: 'Overlay', state: 'planned', scope: 'service' },
      ],
    });
    await settle();

    expect(capabilities.known()).toBe(true);
    expect(capabilities.available('capture')).toBe(true);
    expect(capabilities.reason('capture')).toBeNull();

    expect(capabilities.available('pmd')).toBe(false);
    expect(capabilities.reason('pmd')).toBe('No device connected');

    // Not available and no reason given: the view has nothing to quote, and says so by showing none.
    expect(capabilities.available('overlay')).toBe(false);
    expect(capabilities.reason('overlay')).toBeNull();

    // A capability the service never named is not one the frontend may assume.
    expect(capabilities.available('rtss')).toBe(false);
  });

  it('asks again once the service is there, when the first question found nobody', async () => {
    await settle();

    http
      .expectOne((candidate) => candidate.url === '/api/capabilities')
      .error(new ProgressEvent('error'), { status: 0, statusText: 'Unknown Error' });
    await settle();

    expect(capabilities.known()).toBe(false);

    answerHealth('Healthy');
    await settle();

    http.expectOne((candidate) => candidate.url === '/api/capabilities').flush({
      platform: 'windows',
      osDescription: '',
      processArchitecture: 'X64',
      capabilities: [{ id: 'capture', name: 'Capture', state: 'available', scope: 'service' }],
    });
    await settle();

    expect(capabilities.available('capture')).toBe(true);
  });
});
