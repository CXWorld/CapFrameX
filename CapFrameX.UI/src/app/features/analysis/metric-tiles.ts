import { CdkMenu, CdkMenuGroup, CdkMenuItemRadio, CdkMenuTrigger } from '@angular/cdk/menu';
import { ConnectedPosition } from '@angular/cdk/overlay';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { AnalysisMetricDto, MetricInfoDto } from '../../data-access/analysis-contracts';
import { Icon } from '../../ui/icon/icon';
import { formatValue } from './analysis-format';
import { AnalysisStore } from './analysis-store';
import { MetricStore } from './metric-store';

/** A tile as it is drawn. */
interface TileView {
  readonly metric: AnalysisMetricDto;
  readonly title: string;
  readonly value: string;
  readonly hasValue: boolean;

  /** The line under the value: the frame time, or what the value was measured against. */
  readonly detail: string;
}

/**
 * The row of tiles under the chart: one number each, in frames per second, with the frame time
 * statistic 1.x lists beneath it in milliseconds.
 *
 * Which metric a tile shows is chosen from a menu on its label. The choice is the service's
 * setting, so it holds for every record and in every window, and the analysis follows it at once.
 * A metric the open capture cannot give - the GPU-busy ones without that column - stays in the
 * menu, disabled, with the reason.
 */
@Component({
  selector: 'cx-metric-tiles',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CdkMenu, CdkMenuGroup, CdkMenuItemRadio, CdkMenuTrigger, Icon],
  host: { class: 'cx-metric-tiles', '[class.refreshing]': 'store.refreshing() || metrics.saving()' },
  template: `
    @for (tile of tiles(); track $index; let slot = $index) {
      <section class="tile" role="group" [attr.aria-label]="tile.title">
        <button
          type="button"
          class="label"
          [cdkMenuTriggerFor]="menu"
          [cdkMenuTriggerData]="{ slot, key: tile.metric.key }"
          [cdkMenuPosition]="positions"
          [attr.aria-label]="tile.title + ': choose the metric of this tile'"
          (cdkMenuOpened)="metrics.load()"
        >
          {{ tile.title }}
          <cx-icon name="chevron-down" [size]="12" />
        </button>
        <p class="value">
          {{ tile.value }}
          @if (tile.hasValue) {
            <span class="unit">{{ tile.metric.unit }}</span>
          }
        </p>
        <p class="detail">{{ tile.detail }}</p>
      </section>
    }

    <ng-template #menu let-slot="slot" let-key="key">
      <div class="cx-menu picker" cdkMenu>
        <div class="cx-menu-label">Show on this tile</div>
        <div cdkMenuGroup>
          @for (choice of metrics.choices(); track choice.key) {
            <button
              type="button"
              class="cx-menu-item"
              cdkMenuItemRadio
              [cdkMenuItemChecked]="choice.key === key"
              [cdkMenuItemDisabled]="!computable(choice)"
              [attr.title]="computable(choice) ? choice.description : 'This capture has no GPU-busy times.'"
              (cdkMenuItemTriggered)="choose(slot, choice.key)"
            >
              {{ choice.name }}
              @if (!computable(choice)) {
                <span class="meta">not in this capture</span>
              }
            </button>
          } @empty {
            <div class="cx-menu-label">Loading…</div>
          }
        </div>
      </div>
    </ng-template>
  `,
  styles: `
    :host {
      display: grid;
      flex: none;
      grid-template-columns: repeat(auto-fit, minmax(128px, 1fr));
      gap: var(--cx-space-4);
    }

    /* New numbers are on their way: the old ones stay, a little fainter, rather than blinking out. */
    :host(.refreshing) .value {
      opacity: 0.55;
      transition: opacity 120ms 150ms;
    }

    .tile {
      min-width: 0;
      padding: var(--cx-space-4) var(--cx-space-6) 9px;
      border: 1px solid var(--cx-card-border);
      border-radius: var(--cx-card-radius);
      background: var(--cx-card-bg);
      box-shadow: var(--cx-card-shadow);
    }

    .label {
      display: inline-flex;
      align-items: center;
      gap: 4px;
      max-width: 100%;
      margin: -2px -4px;
      padding: 2px 4px;
      border: 0;
      border-radius: var(--cx-radius-sm);
      background: transparent;
      color: var(--cx-text-muted);
      font-size: 11.5px;
      white-space: nowrap;
      cursor: pointer;
    }

    .label cx-icon {
      opacity: 0;
      transition: opacity 120ms;
    }

    .tile:hover .label cx-icon,
    .label:focus-visible cx-icon,
    .label[aria-expanded='true'] cx-icon {
      opacity: 1;
    }

    .label:hover {
      background: var(--cx-hover);
      color: var(--cx-text);
    }

    .value {
      display: flex;
      align-items: baseline;
      gap: 4px;
      margin-top: 2px;
      font-family: var(--cx-font-display);
      font-size: var(--cx-text-24);
      font-variant-numeric: tabular-nums;
      font-weight: var(--cx-value-weight);
      letter-spacing: -0.02em;
      line-height: 1.2;
      white-space: nowrap;
    }

    .unit {
      color: var(--cx-text-muted);
      font-family: var(--cx-font);
      font-size: var(--cx-text-12);
      font-weight: var(--cx-weight-normal);
      letter-spacing: 0;
    }

    .detail {
      overflow: hidden;
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    /* Twenty metrics, scrolled: short enough to open above a tile, as the positions ask. */
    .picker {
      max-height: 300px;
      overflow-y: auto;
    }

    .meta {
      margin-left: auto;
      padding-left: var(--cx-space-5);
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
    }
  `,
})
export class MetricTiles {
  protected readonly store = inject(AnalysisStore);
  protected readonly metrics = inject(MetricStore);

  /**
   * Above the tile first: the row sits in the lower half of the window, where a list of twenty
   * metrics has no room below it. Below where it is scrolled up, as the fallback.
   */
  protected readonly positions: ConnectedPosition[] = [
    { originX: 'start', originY: 'top', overlayX: 'start', overlayY: 'bottom', offsetY: -4 },
    { originX: 'start', originY: 'bottom', overlayX: 'start', overlayY: 'top', offsetY: 4 },
  ];

  protected readonly tiles = computed<readonly TileView[]>(() => {
    const digits = this.metrics.digits();
    const window = this.store.analysis()?.thresholds.adaptiveStdWindowMs;

    return this.store.metrics().map((metric) => {
      const hasValue = metric.value !== null && metric.value !== undefined;
      const detail =
        metric.key === 'adaptiveStd' && window
          ? `window ${window} ms`
          : metric.milliseconds !== null && metric.milliseconds !== undefined
            ? `${formatValue(metric.milliseconds, digits)} ms`
            : hasValue
              ? ''
              : 'not in this capture';

      return { metric, title: metric.name || metric.label, value: formatValue(metric.value, digits), hasValue, detail };
    });
  });

  /** Whether the open capture can give the metric. */
  protected computable(choice: MetricInfoDto): boolean {
    return choice.source !== 'gpuActive' || this.store.hasGpuActive();
  }

  protected choose(slot: number, key: string): void {
    void this.metrics.choose(
      slot,
      key,
      this.store.metrics().map((metric) => metric.key),
    );
  }
}
