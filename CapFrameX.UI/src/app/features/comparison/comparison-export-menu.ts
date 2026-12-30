import { CdkMenu, CdkMenuItem, CdkMenuTrigger } from '@angular/cdk/menu';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, input, signal } from '@angular/core';

import { saveFile, wordsFor } from '../../core/host/save-file';
import { Icon } from '../../ui/icon/icon';
import { ComparisonChart } from './comparison-chart';
import { ComparisonData } from './comparison-data';
import { ExportTable, comparisonCsv, comparisonFileName, comparisonText, localDecimal } from './comparison-export';
import { varianceRange } from './comparison-format';
import { SharedFiles } from '../../share/shared-files';
import { SavedSets } from './saved-sets';

/**
 * The header's Export menu: the chart on screen as a picture, the table of every capture by metric
 * as CSV or on the clipboard, with the variances after the metrics.
 *
 * Everything in it is what the view shows, laid out for another program (`comparison-export.ts`):
 * the captures in the comparison's order, under the labels they have here, with the numbers the
 * bars and the table read. A file is handed to the browser as a download, which the desktop host
 * turns into a save dialog of the platform. 1.x saves its comparison charts as pictures; the table
 * is new.
 */
@Component({
  selector: 'cx-comparison-export',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CdkMenu, CdkMenuItem, CdkMenuTrigger, Icon],
  host: { class: 'cx-comparison-export' },
  template: `
    <button type="button" class="cx-button" [cdkMenuTriggerFor]="menu" [disabled]="data.entries().length === 0">
      <cx-icon name="download" [size]="15" />
      Export
      <cx-icon name="chevron-down" [size]="14" />
    </button>

    <span class="status" role="status">{{ status() }}</span>

    <ng-template #menu>
      <div class="cx-menu" cdkMenu>
        <button
          type="button"
          class="cx-menu-item"
          cdkMenuItem
          [cdkMenuItemDisabled]="!chart()?.drawable()"
          [attr.title]="chart() ? null : 'No picture of this tab: the table has its numbers'"
          (cdkMenuItemTriggered)="png()"
        >
          Chart as PNG
        </button>
        <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="csv()">Table as CSV</button>
        <hr class="cx-menu-separator" />
        <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="copy()">Copy table</button>
        <hr class="cx-menu-separator" />
        <button type="button" class="cx-menu-item" cdkMenuItem [cdkMenuItemDisabled]="files.busy()" (cdkMenuItemTriggered)="share()">
          Share with its captures…
        </button>
      </div>
    </ng-template>
  `,
  styles: `
    :host {
      display: inline-flex;
      position: relative;
    }

    /*
     * Under the button, so a message never moves the header, and ending where the button ends: it
     * grows towards the heading, where there is room, not out of the workspace.
     */
    .status {
      position: absolute;
      top: calc(100% + 3px);
      right: 0;
      overflow: hidden;
      max-width: 420px;
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
      text-overflow: ellipsis;
      white-space: nowrap;
      pointer-events: none;
    }
  `,
})
export class ComparisonExportMenu {
  /** The chart of the open tab, for its picture; none on a tab without one. */
  readonly chart = input<ComparisonChart | undefined>();

  protected readonly data = inject(ComparisonData);
  private readonly sets = inject(SavedSets);
  protected readonly files = inject(SharedFiles);

  /** What the last export did, for a moment, and for a screen reader. */
  protected readonly status = signal('');

  /** The captures as the table of its own lists them: in the comparison's order, every one. */
  private readonly table = computed<ExportTable>(() => {
    const baseline = this.data.baseline();

    return {
      source: this.data.samples() === 'presents' ? 'Presents' : 'Display changes',
      metrics: this.data.metrics().map((metric) => ({ key: metric.key, label: metric.label })),
      ranges: (this.data.entries().find((entry) => entry.analysis?.variances?.length)?.analysis?.variances ?? []).map(varianceRange),
      captures: this.data.sorted().map((entry) => ({
        label: entry.label,
        game: entry.game,
        createdAt: entry.summary.createdAt,
        baseline: entry.id === baseline?.id,
        values: entry.values,
        stutter: entry.stutter,
        frames: entry.analysis?.window.frameCount ?? null,
        variances: (entry.analysis?.variances ?? []).map((share) => share.percent),
      })),
    };
  });

  /** What a file is named after: the open set, else the one game of the captures. */
  private readonly title = computed(() => this.sets.open()?.name ?? this.data.game() ?? '');

  private clear = 0;

  constructor() {
    inject(DestroyRef).onDestroy(() => clearTimeout(this.clear));
  }

  protected async png(): Promise<void> {
    const chart = this.chart();
    const picture = await chart?.picture();

    if (chart && picture) {
      await this.save(picture, chart.heading(), 'png');
    }
  }

  protected async csv(): Promise<void> {
    await this.save(new Blob([comparisonCsv(this.table())], { type: 'text/csv' }), null, 'csv');
  }

  /** The captures with the comparison as it is on screen, in one file for somebody else. */
  protected async share(): Promise<void> {
    this.say(await this.files.save({ comparison: this.sets.toShare() }, (said) => this.say(said)));
  }

  protected async copy(): Promise<void> {
    const table = this.table();

    try {
      await navigator.clipboard.writeText(comparisonText(table, localDecimal()));
      this.say(`Copied ${table.captures.length} ${table.captures.length === 1 ? 'capture' : 'captures'}`);
    } catch {
      this.say('The clipboard refused the table');
    }
  }

  private async save(file: Blob, part: string | null, extension: string): Promise<void> {
    this.say(wordsFor(await saveFile(file, comparisonFileName(this.title(), part, new Date(), extension))));
  }

  private say(message: string): void {
    clearTimeout(this.clear);
    this.status.set(message);
    this.clear = window.setTimeout(() => this.status.set(''), 4000);
  }
}
