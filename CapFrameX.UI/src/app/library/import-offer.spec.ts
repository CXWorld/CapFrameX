import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';

import { AppSettings } from '../core/settings/app-settings';
import { ImportRunDto, ImportSourceDto } from '../data-access/import-contracts';
import { ImportOffer } from './import-offer';
import { ImportRun } from './import-run';

const LISTED: ImportSourceDto = { path: 'C:/captures', origin: 'CapFrameX 1.x captures', captureCount: 20, bytes: 3, databaseBytes: 1, listed: true };
const NEW: ImportSourceDto = { path: 'E:/more', origin: 'CapFrameX 1.x observed folder', captureCount: 5, bytes: 3, databaseBytes: 1, listed: false };

describe('ImportOffer', () => {
  const sources = signal<ImportSourceDto[]>([]);
  const offered = signal(false);
  const state = signal<ImportRunDto['state']>('none');
  let starts: boolean;
  let saved: unknown[];
  let offer: ImportOffer;

  beforeEach(() => {
    sources.set([LISTED, NEW]);
    offered.set(false);
    state.set('none');
    starts = true;
    saved = [];

    TestBed.configureTestingModule({
      providers: [
        {
          provide: ImportRun,
          useValue: {
            sources,
            offered,
            running: () => state() === 'running',
            ended: () => state() !== 'running' && state() !== 'none',
            watch: () => undefined,
            start: async () => {
              state.set(starts ? 'running' : 'none');

              return starts;
            },
            dismiss: () => state.set('none'),
          },
        },
        { provide: AppSettings, useValue: { save: async (patch: unknown) => void saved.push(patch) } },
      ],
    });

    offer = TestBed.inject(ImportOffer);
  });

  it('is shown while the user was not asked, and not once they were', () => {
    expect(offer.shown()).toBe(true);

    offered.set(true);
    expect(offer.shown()).toBe(false);
  });

  it('is not shown where there is nothing to import', () => {
    sources.set([]);

    expect(offer.shown()).toBe(false);
    expect(offer.reopenable()).toBe(false);
  });

  it('gives way to the import it started, and stays where that did not start', async () => {
    starts = false;
    await offer.accept();
    expect(offer.shown()).toBe(true);

    starts = true;
    await offer.accept();
    expect([offer.shown(), offer.importing()]).toEqual([false, true]);

    state.set('finished');
    expect([offer.shown(), offer.ended()]).toEqual([false, true]);

    offer.dismiss();
    expect([offer.shown(), offer.ended()]).toEqual([false, false]);
  });

  it('has the service remember "Not now", and comes back from the heading', async () => {
    await offer.decline();

    expect(offer.shown()).toBe(false);
    expect(saved).toEqual([{ import: { offered: true } }]);
    expect(offer.reopenable()).toBe(true);

    offer.reopen();
    expect(offer.shown()).toBe(true);
  });

  it('is not brought back for captures that are in the list already', () => {
    offered.set(true);
    sources.set([LISTED]);
    expect(offer.reopenable()).toBe(false);

    sources.set([LISTED, NEW]);
    expect(offer.reopenable()).toBe(true);
  });
});
