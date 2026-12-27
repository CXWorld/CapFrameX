import { Dialog } from '@angular/cdk/dialog';
import { TestBed } from '@angular/core/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { Subject } from 'rxjs';

import { BridgeEvents } from '../../core/bridge/bridge-events';
import { ErrorSurface } from '../../core/http/error-surface';
import { ComparisonClient } from '../../data-access/comparison-client';
import { ComparisonSetSummaryDto } from '../../data-access/comparison-contracts';
import { RecordLibraryStore } from '../../library/record-library-store';
import { ComparisonData } from './comparison-data';
import { ComparisonState } from './comparison-state';
import { SavedSets } from './saved-sets';

describe('SavedSets', () => {
  it('lists what the last answer says, also where one before it comes later', () => {
    const answers: Subject<ComparisonSetSummaryDto[]>[] = [];
    const events = new Subject<{ type: string }>();

    TestBed.configureTestingModule({
      providers: [
        provideZonelessChangeDetection(),
        SavedSets,
        ComparisonState,
        { provide: BridgeEvents, useValue: { events } },
        { provide: ComparisonClient, useValue: { sets: () => answers[answers.push(new Subject()) - 1] } },
        { provide: Dialog, useValue: {} },
        { provide: ErrorSurface, useValue: {} },
        { provide: RecordLibraryStore, useValue: {} },
        { provide: ComparisonData, useValue: {} },
      ],
    });

    const sets = TestBed.inject(SavedSets);
    const one = { id: '1', name: 'one' } as ComparisonSetSummaryDto;
    const two = { id: '2', name: 'two' } as ComparisonSetSummaryDto;

    events.next({ type: 'comparisons.changed' });
    expect(answers).toHaveLength(2);

    answers[1].next([one, two]);
    answers[0].next([one]);
    expect(sets.sets().map((set) => set.name)).toEqual(['one', 'two']);
    expect(sets.loaded()).toBe(true);
  });
});
