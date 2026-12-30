import { HttpClient } from '@angular/common/http';
import { DestroyRef, Injectable, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { EMPTY, Subject, catchError, debounceTime, filter, fromEvent, merge, switchMap, timer } from 'rxjs';

import { silently } from '../http/silent';

/** What is switched on or off on this PC, in step with the service's `SystemSwitchesDto` by hand. */
export interface SystemSwitchesDto {
  readonly resizableBar?: string | null;
  readonly hardwareScheduling?: string | null;
  readonly gameMode?: string | null;

  /** Whether the PC has said all it will. */
  readonly complete: boolean;
}

/** One of them, for the status bar. */
export interface SystemSwitch {
  readonly name: string;
  readonly state: string;

  /** The same, spelled out. */
  readonly title: string;
}

const STATES: Readonly<Record<string, string>> = { Enabled: 'on', Partial: 'partial', Disabled: 'off', 'Not applicable': 'n/a' };

/** What to show of an answer: what the PC said something about, and nothing else. */
export function describeSwitches(answer: SystemSwitchesDto | null): readonly SystemSwitch[] {
  const all = [
    { name: 'ReBAR', full: 'Resizable BAR', value: answer?.resizableBar },
    { name: 'HAGS', full: 'Hardware-accelerated GPU scheduling', value: answer?.hardwareScheduling },
    { name: 'Game Mode', full: 'Windows game mode', value: answer?.gameMode },
  ];

  return all.flatMap(({ name, full, value }) => {
    const state = value ? STATES[value] : undefined;

    return state ? [{ name, state, title: value === 'Not applicable' ? `${full}: not applicable, the graphics are part of the processor` : `${full}: ${state}` }] : [];
  });
}

/**
 * Resizable BAR, hardware scheduling and game mode of this PC, as 1.x has them in its status bar: they change what a game measures, and
 * who compares two captures wants them to be the same.
 *
 * Asked a moment after the start, when the page has read what it needs, and again when the window comes back to the front: the game mode is
 * switched in the settings of Windows. While the PC has not said everything, a few times more.
 */
@Injectable({ providedIn: 'root' })
export class SystemSwitches {
  /** How long after the start, and after an answer that was not all. */
  static readonly DelayMs = 3000;

  private static readonly MostTries = 5;

  private readonly http = inject(HttpClient);
  private readonly answer = signal<SystemSwitchesDto | null>(null);
  private readonly again = new Subject<void>();
  private tries = 0;

  /** What is known, in 1.x's order. */
  readonly switches = computed(() => describeSwitches(this.answer()));

  constructor() {
    merge(timer(SystemSwitches.DelayMs), fromEvent(window, 'focus').pipe(filter(() => this.answer() !== null), debounceTime(500)), this.again)
      .pipe(
        // Silent: a service from before it could say this leaves the place in the status bar empty.
        switchMap(() => this.http.get<SystemSwitchesDto>('/api/app/system', { context: silently() }).pipe(catchError(() => EMPTY))),
        takeUntilDestroyed(inject(DestroyRef)),
      )
      .subscribe((answer) => {
        this.answer.set(answer);

        if (!answer.complete && ++this.tries < SystemSwitches.MostTries) {
          setTimeout(() => this.again.next(), SystemSwitches.DelayMs);
        }
      });
  }
}
