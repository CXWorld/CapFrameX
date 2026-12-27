import { CdkMenu, CdkMenuItem, CdkMenuTrigger } from '@angular/cdk/menu';
import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, Injector, computed, inject, input, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

import { saveFile, wordsFor } from '../../core/host/save-file';
import { AnalysisSeriesDto } from '../../data-access/analysis-contracts';
import { RecordExport } from '../../library/record-export';
import { Icon } from '../../ui/icon/icon';
import { Chart } from '../../visualization/chart';
import { ExportScope, exportFileName, recordJson, seriesCsv, statisticsText } from './analysis-export';
import { seriesUrl } from './analysis-requests';
import { AnalysisStore } from './analysis-store';
import { MetricStore } from './metric-store';

/** The columns a file export carries. */
const EXPORT_KINDS = ['frametimes', 'displaychange', 'pclatency'];

/**
 * The header's Export menu: the chart as a picture, the run as CSV, the record as JSON, the capture as the file CapFrameX keeps
 * one in, or as one for somebody else, the statistics to the clipboard.
 *
 * Everything in it is what the view shows, laid out for another program (`analysis-export.ts`);
 * the frames for the two files are asked for when one is chosen, because the chart's tab may not
 * have them. A file is handed to the browser as a download, which the desktop host turns into a
 * save dialog of the platform.
 */
@Component({
  selector: 'cx-export-menu',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CdkMenu, CdkMenuItem, CdkMenuTrigger, Icon],
  host: { class: 'cx-export-menu' },
  template: `
    <button type="button" class="cx-button primary" [cdkMenuTriggerFor]="menu" [disabled]="!ready()">
      <cx-icon name="download" [size]="15" />
      Export
      <cx-icon name="chevron-down" [size]="14" />
    </button>

    <span class="status" role="status">{{ status() || exports.messageIn('analysis') }}</span>

    <ng-template #menu>
      <div class="cx-menu" cdkMenu>
        <button type="button" class="cx-menu-item" cdkMenuItem [cdkMenuItemDisabled]="!chart()" (cdkMenuItemTriggered)="png()">
          Chart as PNG
        </button>
        <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="csv()">Run as CSV</button>
        <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="json()">Record as JSON</button>
        <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="capture()">Capture file for CapFrameX</button>
        <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="share()">Share…</button>
        <hr class="cx-menu-separator" />
        <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="copy()">Copy statistics</button>
      </div>
    </ng-template>
  `,
  styles: `
    :host {
      display: inline-flex;
      position: relative;
    }

    /* Under the button, so a message never moves the header. */
    .status {
      position: absolute;
      top: calc(100% + 3px);
      right: 0;
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
      white-space: nowrap;
      pointer-events: none;
    }
  `,
})
export class ExportMenu {
  /** The chart on screen, for its picture. */
  readonly chart = input<Chart | undefined>();

  private readonly store = inject(AnalysisStore);
  private readonly metrics = inject(MetricStore);
  private readonly http = inject(HttpClient);
  private readonly injector = inject(Injector);
  protected readonly exports = inject(RecordExport);

  /** What the last export did, for a moment, and for a screen reader. */
  protected readonly status = signal('');

  protected readonly ready = computed(() => this.store.detail() !== null && this.store.analysis() !== null);

  private clear = 0;

  constructor() {
    inject(DestroyRef).onDestroy(() => clearTimeout(this.clear));
  }

  protected async png(): Promise<void> {
    const picture = await this.chart()?.toPng();

    if (picture) {
      await this.save(picture, 'png');
    }
  }

  protected async csv(): Promise<void> {
    const series = await this.frames();

    if (series) {
      await this.save(new Blob([seriesCsv(series)], { type: 'text/csv' }), 'csv');
    }
  }

  protected async json(): Promise<void> {
    const detail = this.store.detail();
    const series = await this.frames();

    if (detail && series) {
      await this.save(new Blob([recordJson(detail, this.store.analysis(), series, this.scope())], { type: 'application/json' }), 'json');
    }
  }

  /** The whole capture, whatever part of it is on screen. */
  protected async capture(): Promise<void> {
    const detail = this.store.detail();

    if (detail) {
      await this.exports.one(detail.summary.id, 'analysis');
    }
  }

  /** The same with a title and a note, for somebody else. */
  protected async share(): Promise<void> {
    const detail = this.store.detail();

    if (detail) {
      const { openShare } = await import('../../share/share-dialog');
      const said = await openShare(this.injector, [detail.summary]);

      if (said) {
        this.exports.tell('analysis', said);
      }
    }
  }

  protected async copy(): Promise<void> {
    const analysis = this.store.analysis();

    if (!analysis) {
      return;
    }

    try {
      await navigator.clipboard.writeText(statisticsText(analysis, this.metrics.digits()));
      this.say('Statistics copied');
    } catch {
      this.say('The clipboard refused the statistics');
    }
  }

  private scope(): ExportScope {
    return { run: this.store.run(), range: this.store.range() };
  }

  /** The frames of the analysed run, every column the files carry. */
  private async frames(): Promise<AnalysisSeriesDto | null> {
    const detail = this.store.detail();

    if (!detail) {
      return null;
    }

    this.say('Preparing…');

    try {
      return await firstValueFrom(this.http.get<AnalysisSeriesDto>(seriesUrl(detail.summary.id, this.store.run(), EXPORT_KINDS)));
    } catch {
      // The interceptor has already put the service's reason on the error surface.
      this.say('');

      return null;
    }
  }

  private async save(file: Blob, extension: string): Promise<void> {
    const detail = this.store.detail();

    if (!detail) {
      return;
    }

    // Nothing is said as long as the dialog of the desktop is open.
    this.say('');
    this.say(wordsFor(await saveFile(file, exportFileName(detail, this.scope(), extension))));
  }

  private say(message: string): void {
    clearTimeout(this.clear);
    this.status.set(message);

    if (message !== '' && message !== 'Preparing…') {
      this.clear = window.setTimeout(() => this.status.set(''), 4000);
    }
  }
}
