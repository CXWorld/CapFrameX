import { ChangeDetectionStrategy, Component, computed, effect, inject, untracked, viewChild } from '@angular/core';

import { NO_CAPTURES_YET } from '../../library/no-captures';
import { RecordLibrary } from '../../library/record-library';
import { RecordLibraryStore } from '../../library/record-library-store';
import { Icon } from '../../ui/icon/icon';
import { TabRow } from '../../ui/tab-row/tab-row';
import { Tabs } from '../../ui/tabs/tabs';
import { Workspace } from '../../ui/workspace/workspace';
import { ComparisonChart } from './comparison-chart';
import { ComparisonData } from './comparison-data';
import { ComparisonExportMenu } from './comparison-export-menu';
import { ComparisonHeader } from './comparison-header';
import { ComparisonNavigator } from './comparison-navigator';
import { ComparisonRecords } from './comparison-records';
import { COMPARISON_TABS, ComparisonState, ComparisonTab } from './comparison-state';
import { ComparisonTable } from './comparison-table';
import { ComparisonVariances } from './comparison-variances';
import { CurveTools } from './curve-tools';
import { LabelMenu } from './label-menu';
import { MetricChips } from './metric-chips';
import { OrderTools } from './order-tools';
import { SavedSets } from './saved-sets';
import { SavedSetsList } from './saved-sets-list';

/**
 * The comparison: several captures side by side, each in the colour it keeps in every chart.
 *
 * Which captures is the record library's selection of several, in the order they were chosen - a
 * click chooses one, Ctrl+click and the card's box add and remove, as the list's comment says. The
 * n-th chosen capture takes the n-th series colour, in the list and here alike.
 *
 * The tabs, as the mockup has them: the bars with the frame times and the differences under them;
 * the frame times or the frame rate over time, with an overview to zoom and pan and the range every
 * number is cut to; the L-shape; the variances from frame to frame; the distribution; the table of
 * every capture by metric, beyond the eight a chart draws. Which tab is open is in the URL (`ComparisonNavigator`).
 */
@Component({
  selector: 'cx-comparison-view',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    ComparisonChart,
    ComparisonExportMenu,
    ComparisonHeader,
    ComparisonRecords,
    ComparisonTable,
    ComparisonVariances,
    CurveTools,
    Icon,
    LabelMenu,
    MetricChips,
    OrderTools,
    RecordLibrary,
    SavedSetsList,
    TabRow,
    Tabs,
    Workspace,
  ],
  providers: [ComparisonData, SavedSets, ComparisonNavigator],
  host: { class: 'cx-comparison-view' },
  template: `
    <cx-record-library selection="multiple" scope="comparison" [seriesColors]="true">
      <cx-saved-sets-list cxListSection />
    </cx-record-library>

    <cx-workspace>
      <cx-comparison-header>
        @if (state.range(); as range) {
          <span class="range" cxStatus>
            <span class="dot" aria-hidden="true">·</span>
            Range {{ range.start.toFixed(1) }}–{{ range.end.toFixed(1) }} s
            <button
              type="button"
              class="cx-icon-button reset"
              aria-label="Reset the range"
              title="Compute every number over all of each capture again"
              (click)="data.resetRange()"
            >
              <cx-icon name="x" [size]="13" />
            </button>
          </span>
        }

        <cx-comparison-export [chart]="chart()" />
        <button
          #saveAsButton
          type="button"
          class="cx-button"
          [disabled]="data.entries().length === 0 || sets.saving()"
          (click)="saveAs(saveAsButton)"
        >
          <cx-icon name="copy" [size]="15" />
          Save as
        </button>
        <button
          #saveButton
          type="button"
          class="cx-button primary"
          [disabled]="!canSave()"
          [attr.title]="sets.open() ? 'Save the comparison into ' + sets.open()!.name : 'Save the comparison as a set'"
          (click)="save(saveButton)"
        >
          <cx-icon name="device-floppy" [size]="15" />
          Save set
        </button>
      </cx-comparison-header>

      @if (missing().length > 0) {
        <div class="missing" role="status">
          <cx-icon name="alert-triangle" [size]="15" />
          <span class="text">
            {{ missing().length === 1 ? 'One capture' : missing().length + ' captures' }} of this set
            {{ missing().length === 1 ? 'is' : 'are' }} no longer in the library: {{ missingNames() }}.
          </span>
          <button type="button" class="cx-button ghost" (click)="sets.dropMissing()">Take {{ missing().length === 1 ? 'it' : 'them' }} out of the set</button>
        </div>
      }

      @if (data.entries().length > 0) {
        <cx-tab-row>
          <cx-tabs [tabs]="tabs" [selected]="navigator.tab()" label="Comparison views" (selectedChange)="show($event)" />
          <div cxTools>
            @switch (navigator.tab()) {
              @case ('bars') {
                <cx-order-tools />
              }
              @case ('table') {
                <cx-order-tools />
              }
              @case ('variances') {
                <cx-order-tools />
              }
              @case ('frametimes') {
                <cx-curve-tools />
              }
            }
          </div>
        </cx-tab-row>

        <div class="row">
          @if (navigator.tab() === 'bars' || navigator.tab() === 'table') {
            <cx-metric-chips />
          }
          <span class="grow"></span>
          <cx-label-menu />
          @if (navigator.tab() === 'bars' || navigator.tab() === 'table') {
            <span class="source" title="1.x computes a comparison's numbers over the frames as presented">FPS · source: presents</span>
          }
          @if (navigator.tab() === 'variances') {
            <span class="source" title="Computed over the frames as presented, run by run">source: presents</span>
          }
        </div>

        @switch (navigator.tab()) {
          @case ('bars') {
            <cx-comparison-records />
            <div class="below">
              <cx-comparison-chart kind="frametimes" />
              <cx-comparison-table />
            </div>
          }
          @case ('frametimes') {
            <cx-comparison-chart class="fill" kind="frametimes" [brush]="true" />
          }
          @case ('lshape') {
            <cx-comparison-chart class="fill" kind="lshape" />
          }
          @case ('variances') {
            <cx-comparison-variances class="table" />
          }
          @case ('distribution') {
            <cx-comparison-chart class="fill" kind="distribution" />
          }
          @case ('table') {
            <cx-comparison-table class="table" shape="values" />
          }
        }
      } @else {
        <div class="empty">
          <p class="lead">Nothing to compare yet.</p>
          @if (library.empty()) {
            <p>{{ noCaptures }}</p>
          } @else {
            <p>
              Choose captures in the list: a click chooses one, Ctrl+click or the box in front of a card adds
              another, Shift+click a range. Each takes the colour it keeps in every chart.
            </p>
          }
        </div>
      }
    </cx-workspace>
  `,
  styles: `
    :host {
      display: flex;
      flex: 1;
      min-width: 0;
    }

    .row {
      display: flex;
      flex: none;
      flex-wrap: wrap;
      align-items: center;
      gap: var(--cx-space-2) var(--cx-space-4);
      min-width: 0;
    }

    .grow {
      flex: 1;
    }

    .source {
      color: var(--cx-text-muted);
      font-size: 11.5px;
      white-space: nowrap;
    }

    .missing {
      display: flex;
      flex: none;
      align-items: center;
      gap: var(--cx-space-3);
      padding: var(--cx-space-3) var(--cx-space-5);
      border-radius: var(--cx-radius);
      background: var(--cx-warn-bg);
      color: var(--cx-text);
      font-size: var(--cx-text-12);
    }

    .missing cx-icon {
      flex: none;
      color: var(--cx-warn);
    }

    .missing .text {
      flex: 1;
      min-width: 0;
    }

    .missing .cx-button {
      flex: none;
      height: 26px;
      font-size: 11.5px;
    }

    .range {
      display: inline-flex;
      align-items: center;
      gap: 4px;
      color: var(--cx-text-accent);
      font-weight: var(--cx-weight-medium);
    }

    .range .dot {
      color: var(--cx-text-muted);
    }

    .reset {
      width: 18px;
      height: 18px;
    }

    /* What lies under the bars fills the window, and keeps a chart's height where it cannot. */
    .below {
      display: grid;
      flex: 1;
      grid-template-columns: minmax(0, 1.25fr) minmax(0, 1fr);
      gap: var(--cx-space-4);
      min-height: 220px;
    }

    /*
     * A narrow workspace has no room for the chart beside the table without cutting the table's
     * columns off: the table goes under the chart, which keeps a height of its own, and the
     * workspace scrolls.
     */
    @container cx-workspace (max-width: 760px) {
      .below {
        flex: none;
        grid-template-columns: minmax(0, 1fr);
        grid-template-rows: 260px auto;
      }
    }

    .table {
      flex: none;
      max-height: 100%;
    }

    .fill {
      flex: 1;
      min-height: 260px;
    }

    .empty {
      max-width: 46ch;
      margin: auto;
      color: var(--cx-text-faint);
      font-size: var(--cx-text-12);
      line-height: 1.5;
      text-align: center;
    }

    .lead {
      margin-bottom: var(--cx-space-2);
      color: var(--cx-text-muted);
      font-size: var(--cx-text-13);
      font-weight: var(--cx-weight-medium);
    }
  `,
})
export class ComparisonView {
  protected readonly data = inject(ComparisonData);
  protected readonly state = inject(ComparisonState);
  protected readonly navigator = inject(ComparisonNavigator);
  protected readonly sets = inject(SavedSets);
  protected readonly library = inject(RecordLibraryStore);
  protected readonly noCaptures = NO_CAPTURES_YET;
  protected readonly tabs = COMPARISON_TABS;

  /** The chart of the open tab, for the export of its picture; the table's tab has none. */
  protected readonly chart = viewChild(ComparisonChart);

  /** The open set's records the library no longer has. */
  protected readonly missing = computed(() => this.sets.open()?.missing ?? []);

  protected readonly missingNames = computed(() =>
    this.missing()
      .map((item) => item.label || item.caption || 'a capture without a name')
      .join(', '),
  );

  /** A set to save into that changed, or a comparison that was never saved. */
  protected readonly canSave = computed(
    () => this.data.entries().length > 0 && !this.sets.saving() && (this.sets.open() === null || this.sets.modified()),
  );

  constructor() {
    // An empty comparison is no set: clearing every capture lets go of the open one.
    effect(() => {
      const empty = this.data.entries().length === 0;

      untracked(() => {
        if (empty && this.state.openSet() && this.sets.opening() === null) {
          this.navigator.closeSet();
        }
      });
    });

    // The frames are read once a tab that draws them is open, and kept from then on.
    effect(() => {
      const tab = this.navigator.tab();

      if (tab === 'bars' || tab === 'frametimes') {
        this.data.wantFrames();
      }
    });
  }

  protected async save(button: HTMLElement): Promise<void> {
    if (await this.sets.save(button)) {
      this.navigator.followOpenSet();
    }
  }

  protected async saveAs(button: HTMLElement): Promise<void> {
    if (await this.sets.saveAs(button)) {
      this.navigator.followOpenSet();
    }
  }

  /** Used by the tabs' output, which carries a plain string. */
  protected show(tab: string): void {
    this.navigator.show(tab as ComparisonTab);
  }
}
