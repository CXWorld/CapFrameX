import { TestBed } from '@angular/core/testing';

import { ErrorSurface } from '../http/error-surface';
import { HostFiles } from './host-files';

describe('HostFiles', () => {
  afterEach(() => delete window.cxHost);

  it('offers nothing in a browser tab', async () => {
    const files = TestBed.inject(HostFiles);

    expect(files.available).toBe(false);
    expect(await files.choose('import')).toBeNull();
    await files.open('logs');
    await files.reveal('id');
    expect(TestBed.inject(ErrorSurface).errors()).toEqual([]);
  });

  it('names what it means and says why nothing was shown', async () => {
    const asked: string[] = [];
    let answer = 'shown';

    window.cxHost = {
      files: {
        chooseFolder: async (purpose) => (asked.push(purpose), purpose === 'captures' ? 'D:\\Captures' : null),
        openFolder: async (folder) => (asked.push(folder), answer),
        revealRecord: async (id) => (asked.push(id), answer),
      },
    };

    const files = TestBed.inject(HostFiles);
    const errors = TestBed.inject(ErrorSurface);

    expect(files.available).toBe(true);
    expect(await files.choose('captures')).toBe('D:\\Captures');
    expect(await files.choose('import')).toBeNull();
    await files.open('data');
    expect(errors.errors()).toEqual([]);

    answer = 'missing';
    await files.reveal('id-1');
    answer = 'failed';
    await files.open('logs');

    expect(asked).toEqual(['captures', 'import', 'data', 'id-1', 'logs']);
    expect(errors.errors().map((error) => error.title)).toEqual(['The folder was not opened.', 'The file was not shown.']);
  });
});
