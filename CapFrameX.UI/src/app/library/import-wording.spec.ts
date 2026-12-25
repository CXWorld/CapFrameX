import { NO_IMPORT } from './import-run';
import { captures, ending, fileName, fileSize, outcome } from './import-wording';

describe('the words of an import', () => {
  it('counts captures', () => {
    expect([captures(1), captures(306), captures(12_345)]).toEqual(['1 capture', '306 captures', '12,345 captures']);
  });

  it('says a size as the file manager does', () => {
    expect([0, 700, 90_000, 1_600_000, 19_900_000, 506_500_000, 1_060_000_000, 1_720_000_000_000].map(fileSize)).toEqual([
      '0 KB',
      '1 KB',
      '88 KB',
      '1.5 MB',
      '19 MB',
      '483 MB',
      '1.0 GB',
      '1.6 TB',
    ]);
  });

  it('leaves out what did not happen', () => {
    expect(outcome({ ...NO_IMPORT, imported: 306 })).toBe('306 imported');
    expect(outcome({ ...NO_IMPORT, imported: 1300, alreadyKnown: 4, failed: 2 })).toBe('1,300 imported · 4 in the database already · 2 failed');
  });

  it('says how it ended', () => {
    expect(ending({ ...NO_IMPORT, state: 'finished', total: 3 })).toBe('Import finished');
    expect(ending({ ...NO_IMPORT, state: 'finished' })).toBe('No captures found');
    expect(ending({ ...NO_IMPORT, state: 'cancelled' })).toBe('Import stopped');
    expect(ending({ ...NO_IMPORT, state: 'failed' })).toBe('Import failed');
  });

  it('finds the name in either kind of path', () => {
    expect([fileName('C:\\a\\b.json'), fileName('/home/a/b.json'), fileName('b.json')]).toEqual(['b.json', 'b.json', 'b.json']);
  });
});
