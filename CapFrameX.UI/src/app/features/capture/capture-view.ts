import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject } from '@angular/core';

import { AppMode } from '../../core/shell/app-mode';
import { Icon } from '../../ui/icon/icon';
import { PageHeader } from '../../ui/page-header/page-header';
import { Workspace } from '../../ui/workspace/workspace';
import { LiveChart } from '../../visualization/live-chart';
import { CaptureHistory } from './capture-history';
import { CaptureLog } from './capture-log';
import { CapturePanel } from './capture-panel';
import { CaptureProcesses } from './capture-processes';
import { CaptureSettings } from './capture-settings';
import { CaptureState } from './capture-state';
import { CaptureStore } from './capture-store';

/** How the automatic selection's reasons read in the header. */
const REASONS: Readonly<Record<string, string>> = {
  pinned: 'pinned',
  onlyCandidate: 'the only process presenting',
  gpuDominant: 'busiest on the GPU',
  previousTarget: 'kept from before',
  lastForeground: 'last in the foreground',
  foregroundAtCapture: 'in the foreground',
  onlyActive: 'the only one presenting lately',
  knownGame: 'a known game',
  presentsLikeAGame: 'presents like a game',
  sameExecutable: 'one executable',
};

/**
 * The capture view: the presenting processes beside the capture of the one that is the target -
 * its state and live numbers, the live frame times, the run history, the settings and the log.
 *
 * The view holds the capture store while it is open, which keeps the process list polled and the
 * service's frame source running; leaving the view lets both go.
 */
@Component({
  selector: 'cx-capture-view',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    CaptureHistory,
    CaptureLog,
    CapturePanel,
    CaptureProcesses,
    CaptureSettings,
    CaptureState,
    Icon,
    LiveChart,
    PageHeader,
    Workspace,
  ],
  host: { class: 'cx-capture-view', '[class.compact]': 'mode.compact()' },
  template: `
    @if (mode.compact()) {
      <!-- The compact Capture window (UI plan 4a): the control column alone, the process list
           folded into its target picker. The page heading stays for whoever reads by headings;
           the window's title bar already shows the name. -->
      <cx-workspace>
        <cx-page-header class="cx-visually-hidden" heading="Capture" [subheading]="subheading()" />
        <cx-capture-panel />
      </cx-workspace>
    } @else {
    <cx-capture-processes />

    <cx-workspace>
      <cx-page-header heading="Capture" [subheading]="subheading()">
        <div class="actions">
          <button
            type="button"
            class="cx-button ghost"
            [disabled]="!store.history()?.runs?.length"
            (click)="store.resetHistory()"
          >
            <cx-icon name="history" [size]="15" />
            Reset history
            @if (store.settings()?.resetHistoryHotkey; as key) {
              <kbd>{{ key }}</kbd>
            }
          </button>
          <button
            type="button"
            class="cx-button large"
            [class.primary]="!store.running()"
            [class.danger]="store.running()"
            [disabled]="!canPress()"
            (click)="store.toggle()"
          >
            <cx-icon [name]="store.running() ? 'player-stop' : 'player-record'" [size]="16" />
            {{ buttonLabel() }}
            @if (store.settings()?.hotkey; as key) {
              <kbd>{{ key }}</kbd>
            }
          </button>
        </div>
      </cx-page-header>

      <cx-capture-state [live]="store.live()" />

      <div class="grid">
        <section class="live">
          <div class="card-h">
            <h4>Live frame times</h4>
            <span class="legend" aria-hidden="true">
              <span><i class="series"></i>Frame time</span>
              <span><i class="average"></i>Moving average</span>
              <span><i class="now"></i>Now</span>
            </span>
          </div>
          @if (store.liveChart(); as chart) {
            <cx-live-chart [data]="chart" />
          } @else {
            <p class="placeholder">{{ liveNote() }}</p>
          }
        </section>

        <cx-capture-history [live]="store.live()" />
        <cx-capture-settings />
        <cx-capture-log />
      </div>
    </cx-workspace>
    }
  `,
  styles: `
    :host {
      display: flex;
      flex: 1;
      min-width: 0;
    }

    /* The panel brings its own spacing; the workspace only scrolls it where the window is short,
       and starts below a header bar that lies over it (GNOME). */
    :host(.compact) cx-workspace {
      padding: var(--cx-pane-header) 0 0;
      gap: 0;
    }

    .actions {
      display: flex;
      flex: none;
      align-items: center;
      gap: var(--cx-space-4);
    }

    .cx-button.large {
      height: 36px;
      padding: 0 var(--cx-space-6);
      font-size: var(--cx-text-13);
    }

    .cx-button.large kbd {
      border-color: rgb(255 255 255 / 0.3);
      background: rgb(255 255 255 / 0.16);
      color: inherit;
    }

    .cx-button:disabled kbd {
      opacity: 0.6;
    }

    /*
     * The first row is as tall as the run history needs - its table grows with the runs of a
     * history - and takes what the window has left; the second is as tall as the settings. Where
     * the window is too short for both, the workspace scrolls rather than one card lying over
     * another, which is why the grid never shrinks below what it holds.
     */
    .grid {
      display: grid;
      flex: 1 0 auto;
      grid-template-columns: minmax(0, 1fr) 332px;
      grid-template-rows: minmax(min-content, 1fr) auto;
      gap: var(--cx-space-5);
      min-height: 480px;
    }

    /* The log fills the height the settings card gives its row and scrolls in it, however long it is. */
    cx-capture-log {
      contain: size;
    }

    .live {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-4);
      min-width: 0;
      min-height: 250px;
      padding: var(--cx-space-5) var(--cx-space-6);
      border: 1px solid var(--cx-card-border);
      border-radius: var(--cx-card-radius);
      background: var(--cx-card-bg);
      box-shadow: var(--cx-card-shadow);
    }

    /* In a narrow card the legend goes under the heading instead of breaking it into three lines. */
    .card-h {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: var(--cx-space-2) var(--cx-space-3);
      color: var(--cx-heading-color);
    }

    h4 {
      flex: 1;
      font-size: var(--cx-heading-size);
      font-weight: var(--cx-heading-weight);
      letter-spacing: var(--cx-heading-spacing);
      text-transform: var(--cx-heading-transform);
      white-space: nowrap;
    }

    .legend {
      display: flex;
      gap: var(--cx-space-5);
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
      letter-spacing: 0;
      text-transform: none;
    }

    .legend span {
      display: inline-flex;
      align-items: center;
      gap: 5px;
    }

    .legend i {
      width: 10px;
      height: 2px;
      border-radius: 1px;
    }

    .legend .series {
      background: var(--cx-series-1);
    }

    .legend .average {
      background: var(--cx-text);
      opacity: 0.55;
    }

    .legend .now {
      background: var(--cx-alert);
    }

    cx-live-chart {
      flex: 1;
    }

    .placeholder {
      margin: auto;
      color: var(--cx-text-faint);
      font-size: var(--cx-text-12);
    }
  `,
})
export class CaptureView {
  protected readonly store = inject(CaptureStore);
  protected readonly mode = inject(AppMode);

  constructor() {
    // The view's route is active while the view exists: holding the store for its lifetime is
    // holding it while the route is active, and lets it go when the user moves on.
    inject(DestroyRef).onDestroy(this.store.acquire());
  }

  protected readonly subheading = computed(() => {
    const target = this.store.target();
    const source = this.store.status()?.source;
    const parts: string[] = [];

    if (!this.store.available()) {
      return this.store.unavailableReason() ?? 'This service cannot capture.';
    }

    if (target) {
      const reason = REASONS[target.reason] ?? target.reason;
      parts.push(target.processName);
      parts.push(target.pinned ? 'pinned' : target.candidates > 1 ? `auto-selected from ${target.candidates} processes` : reason);
    } else {
      parts.push('No target');
    }

    if (source) {
      parts.push(source);
    }

    return parts.join(' · ');
  });

  protected readonly canPress = computed(() => {
    if (this.store.busy() || !this.store.available()) {
      return false;
    }

    const state = this.store.state();

    return state === 'armed' || state === 'capturing' || state === 'delay';
  });

  protected readonly buttonLabel = computed(() => {
    switch (this.store.state()) {
      case 'capturing':
        return 'Stop capture';
      case 'delay':
        return 'Cancel';
      case 'processing':
        return 'Processing…';
      default:
        return 'Start capture';
    }
  });

  protected readonly liveNote = computed(() =>
    this.store.state() === 'idle' ? 'The frame times of the target appear here.' : 'Waiting for frames…',
  );
}
