import { SharedCaptureDto, SharedFileDto } from '../data-access/share-contracts';
import { detailOf, nameOf, originOf, resultOf } from './share-wording';

const CAPTURE: SharedCaptureDto = { index: 0, file: 'a.json', durationSeconds: 59.7, runCount: 1, frameCount: 6000 };

describe('what a shared file says', () => {
  it('says how much is in it and where it comes from, as far as it says so itself', () => {
    const file: SharedFileDto = { captures: [CAPTURE, CAPTURE], createdBy: 'CapFrameX 2.0.0.0', createdAt: '2026-12-27T12:00:00Z' };

    expect(originOf(file)).toBe('2 captures · CapFrameX 2.0.0.0 · 27 Dec 2026');
    expect(originOf({ captures: [CAPTURE] })).toBe('1 capture');
  });

  it('calls a capture by its game, and by its file where it names none', () => {
    expect(nameOf({ ...CAPTURE, gameName: 'Doom', processName: 'doom' })).toBe('Doom');
    expect(nameOf({ ...CAPTURE, processName: 'doom' })).toBe('doom');
    expect(nameOf(CAPTURE)).toBe('a.json');
    expect(detailOf(CAPTURE)).toBe('60 s');
    expect(detailOf({ ...CAPTURE, capturedAt: '2026-10-26T12:00:00Z', runCount: 3, comment: 'stock' })).toBe('26 Oct 2026 · 60 s · 3 runs · stock');
  });

  it('says what came of it, and that nothing did', () => {
    const nothing = { imported: 0, alreadyKnown: 0, failed: 0, errors: [], recordIds: [] };

    expect(resultOf(nothing)).toBe('Nothing was imported');
    expect(resultOf({ ...nothing, imported: 2, alreadyKnown: 1, failed: 1, comparisonName: 'Drivers (2)' })).toBe(
      '2 captures imported · 1 was there already · 1 failed · comparison "Drivers (2)" saved',
    );
  });
});
