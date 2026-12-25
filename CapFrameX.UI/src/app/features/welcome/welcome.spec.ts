import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';

import { AppSettings } from '../../core/settings/app-settings';
import { AppSettingsDto } from '../../data-access/contracts';
import { Welcome } from './welcome';

describe('Welcome', () => {
  const settings = signal<Partial<AppSettingsDto> | null>(null);
  let welcome: Welcome;

  beforeEach(() => {
    settings.set(null);
    TestBed.configureTestingModule({ providers: [{ provide: AppSettings, useValue: { settings } }] });
    welcome = TestBed.inject(Welcome);
  });

  it('is due only where the service says that nobody has answered', () => {
    // Nothing is known before the service has answered, and one from before the page never says it.
    expect(welcome.due()).toBe(false);

    settings.set({});
    expect(welcome.due()).toBe(false);

    settings.set({ welcome: { answered: true } });
    expect(welcome.due()).toBe(false);

    settings.set({ welcome: { answered: false } });
    expect(welcome.due()).toBe(true);
  });
});
