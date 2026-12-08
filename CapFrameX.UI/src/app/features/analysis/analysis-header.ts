import { CdkMenu, CdkMenuGroup, CdkMenuItemRadio, CdkMenuTrigger } from '@angular/cdk/menu';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { RecordEditor } from '../../library/record-editor';
import { RecordLibraryStore } from '../../library/record-library-store';
import { Icon } from '../../ui/icon/icon';
import { PageHeader } from '../../ui/page-header/page-header';
import { formatCaptured, formatDuration, formatFrames, formatRange } from './analysis-format';
import { AnalysisNavigator } from './analysis-navigator';
import { AnalysisStore } from './analysis-store';
import { SeriesStore } from './series-store';

/**
 * The title of the open record, what it covers, and what can be done with it.
 *
 * The subheading says when it was captured, how long and how many frames the analysed run holds,
 * which run that is - a menu, for a record of several - and the analysis range with a way back to
 * the whole run. Every one of those choices goes through the URL.
 */
@Component({
  selector: 'cx-analysis-header',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CdkMenu, CdkMenuGroup, CdkMenuItemRadio, CdkMenuTrigger, Icon, PageHeader],
  host: { class: 'cx-analysis-header' },
  template: `
    <cx-page-header [heading]="heading()">
      <p class="subheading" cxSubheading>
        <span>{{ facts() }}</span>

        @if (store.runs().length > 1) {
          <span class="dot" aria-hidden="true">·</span>
          <button type="button" class="link" [cdkMenuTriggerFor]="runMenu" aria-label="Choose the run to analyse">
            {{ runLabel() }}
            <cx-icon name="chevron-down" [size]="13" />
          </button>
        }

        @if (store.range(); as range) {
          <span class="dot" aria-hidden="true">·</span>
          <span class="range">
            Range {{ rangeText() }}
            <button
              type="button"
              class="cx-icon-button reset"
              aria-label="Reset the analysis range"
              title="Analyse the whole run again"
              (click)="navigator.resetRange()"
            >
              <cx-icon name="x" [size]="13" />
            </button>
          </span>
        }
      </p>

      <div class="actions">
        <button #editButton type="button" class="cx-button ghost" [disabled]="!store.detail()" (click)="edit(editButton)">
          <cx-icon name="pencil" [size]="15" />
          Edit info
        </button>
        <button
          type="button"
          class="cx-button"
          [disabled]="!series.viewIsNewRange()"
          title="Compute every number for the part of the run on screen"
          (click)="setRange()"
        >
          Set as analysis range
        </button>
        <ng-content />
      </div>
    </cx-page-header>

    <ng-template #runMenu>
      <div class="cx-menu" cdkMenu>
        <div class="cx-menu-label">Analyse</div>
        <div cdkMenuGroup>
          <button
            type="button"
            class="cx-menu-item"
            cdkMenuItemRadio
            [cdkMenuItemChecked]="store.run() === null"
            (cdkMenuItemTriggered)="navigator.selectRun(null)"
          >
            All {{ store.runs().length }} runs together
          </button>
          @for (run of store.runs(); track run.index) {
            <button
              type="button"
              class="cx-menu-item"
              cdkMenuItemRadio
              [cdkMenuItemChecked]="store.run() === run.index"
              (cdkMenuItemTriggered)="navigator.selectRun(run.index)"
            >
              Run {{ run.index + 1 }}
              <span class="meta">{{ duration(run.durationSeconds) }} · {{ frames(run.frameCount) }}</span>
            </button>
          }
        </div>
      </div>
    </ng-template>
  `,
  styles: `
    :host {
      display: block;
      flex: none;
    }

    .subheading {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 0 6px;
      margin-top: 1px;
      color: var(--cx-text-muted);
      font-size: var(--cx-text-12);
    }

    .link {
      display: inline-flex;
      align-items: center;
      gap: 2px;
      padding: 0;
      border: 0;
      background: transparent;
      color: var(--cx-text-accent);
      font: inherit;
      font-weight: var(--cx-weight-medium);
      cursor: pointer;
    }

    .link:hover {
      text-decoration: underline;
    }

    .range {
      display: inline-flex;
      align-items: center;
      gap: 2px;
      color: var(--cx-text-accent);
      font-weight: var(--cx-weight-medium);
    }

    .reset {
      width: 18px;
      height: 18px;
    }

    .actions {
      display: flex;
      flex: none;
      gap: 6px;
    }

    .meta {
      margin-left: auto;
      padding-left: var(--cx-space-5);
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
    }
  `,
})
export class AnalysisHeader {
  protected readonly store = inject(AnalysisStore);
  protected readonly series = inject(SeriesStore);
  protected readonly navigator = inject(AnalysisNavigator);

  private readonly library = inject(RecordLibraryStore);
  private readonly editor = inject(RecordEditor);

  protected readonly duration = formatDuration;
  protected readonly frames = formatFrames;

  protected readonly heading = computed(() => {
    const summary = this.store.detail()?.summary;

    return summary?.gameName || summary?.name || '';
  });

  /** "Captured today at 16:10 · 60.0 s · 8,538 frames", for the run being analysed. */
  protected readonly facts = computed(() => {
    const detail = this.store.detail();

    if (!detail) {
      return '';
    }

    const run = this.store.run();
    const shown = run === null ? null : this.store.runs()[run];
    const summary = this.library.selected() ?? detail.summary;

    return [
      `Captured ${formatCaptured(summary.createdAt)}`,
      formatDuration(shown?.durationSeconds ?? detail.summary.durationSeconds),
      formatFrames(shown?.frameCount ?? detail.summary.frameCount),
    ].join(' · ');
  });

  /** "Run 2 of 3", or "All 3 runs" for the aggregate the record opens with. */
  protected readonly runLabel = computed(() => {
    const run = this.store.run();
    const count = this.store.runs().length;

    return run === null ? `All ${count} runs` : `Run ${run + 1} of ${count}`;
  });

  protected readonly rangeText = computed(() => {
    const range = this.store.range();

    return range ? formatRange(range) : '';
  });

  /** Opens the record's "Edit info". What it changes reaches this view through the store. */
  protected edit(button: HTMLElement): void {
    const id = this.library.selectedId();

    if (id !== null) {
      void this.editor.edit(id, { returnFocusTo: button });
    }
  }

  protected setRange(): void {
    const view = this.series.view();

    if (view) {
      this.navigator.setRange(view);
    }
  }
}
