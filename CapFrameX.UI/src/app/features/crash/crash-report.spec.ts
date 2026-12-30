import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationRef, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';

import { AppSettings } from '../../core/settings/app-settings';
import { AppSettingsDto } from '../../data-access/contracts';
import { CrashReport } from './crash-report';

const REPORT = { reportId: 'one', createdUtc: '2026-12-27T10:00:00Z', appVersion: '2.0.1.7', component: 'service', os: 'Windows', error: 'error', log: 'log' };

describe('CrashReport', () => {
  const settings = signal<Partial<AppSettingsDto> | null>(null);
  let crash: CrashReport;
  let http: HttpTestingController;

  beforeEach(() => {
    settings.set(null);
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), { provide: AppSettings, useValue: { settings } }],
    });
    http = TestBed.inject(HttpTestingController);
    crash = TestBed.inject(CrashReport);
    TestBed.tick();
  });

  const settle = () => TestBed.inject(ApplicationRef).whenStable();

  it('waits for the page of the first start', async () => {
    http.expectOne('/api/crash-report').flush(REPORT);
    await settle();
    expect(crash.due()).toBeNull();

    settings.set({ welcome: { answered: false } });
    expect(crash.due()).toBeNull();

    settings.set({ welcome: { answered: true } });
    expect(crash.due()).toEqual(REPORT);
  });

  it('has nothing to ask where nothing happened, or where the service knows no reports', async () => {
    settings.set({ welcome: { answered: true } });
    http.expectOne('/api/crash-report').flush(null, { status: 204, statusText: 'No Content' });
    await settle();

    expect(crash.due()).toBeNull();
  });
});
