import { CdkMenu, CdkMenuItem, CdkMenuTrigger } from '@angular/cdk/menu';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { Icon } from '../../ui/icon/icon';
import { ComparisonData } from './comparison-data';
import { ComparisonState, MAXIMUM_METRICS } from './comparison-state';

/** How strongly each metric's chip carries the accent, as its bar carries the capture's colour. */
const CHIP_OPACITY = [1, 0.82, 0.6];

/**
 * The metrics of the bars, first to third, as chips: a cross takes one out, "Add metric" adds one
 * of the catalogue, as long as there are fewer than three. 1.x's three metric choices, with the
 * order of the chips as the order of the bars.
 */
@Component({
  selector: 'cx-metric-chips',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CdkMenu, CdkMenuItem, CdkMenuTrigger, Icon],
  host: { class: 'cx-metric-chips', role: 'group', 'aria-label': 'Metrics of the comparison' },
  template: `
    <span class="caption" aria-hidden="true">Metrics</span>

    @for (metric of data.metrics(); track metric.key; let index = $index) {
      <span class="chip" [style.opacity]="opacity(index)">
        {{ metric.description }}
        @if (data.metrics().length > 1) {
          <button
            type="button"
            class="remove"
            [attr.aria-label]="'Remove ' + metric.description"
            (click)="state.removeMetric(metric.key)"
          >
            <cx-icon name="x" [size]="12" />
          </button>
        }
      </span>
    }

    @if (data.metrics().length < maximum) {
      <button type="button" class="add" [cdkMenuTriggerFor]="menu" [disabled]="offered().length === 0">
        <cx-icon name="plus" [size]="13" />
        Add metric
      </button>
    }

    <ng-template #menu>
      <div class="cx-menu metrics" cdkMenu>
        @for (metric of offered(); track metric.key) {
          <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="state.addMetric(metric.key)">
            {{ metric.description }}
          </button>
        }
      </div>
    </ng-template>
  `,
  styles: `
    :host {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 6px;
      min-width: 0;
    }

    .caption {
      margin-right: 2px;
      color: var(--cx-text-muted);
      font-size: 11.5px;
    }

    .chip,
    .add {
      display: inline-flex;
      align-items: center;
      gap: 5px;
      height: 24px;
      padding: 0 9px;
      border: 1px solid var(--cx-chip-border);
      border-radius: var(--cx-chip-radius);
      background: var(--cx-chip-bg);
      color: var(--cx-text-muted);
      font: inherit;
      font-size: 11.5px;
      white-space: nowrap;
    }

    .chip {
      padding-right: 4px;
      border-color: var(--cx-line-accent);
      background: var(--cx-bg-accent);
      color: var(--cx-text-accent);
    }

    .remove {
      display: inline-grid;
      place-items: center;
      width: 18px;
      height: 18px;
      padding: 0;
      border: 0;
      border-radius: 50%;
      background: transparent;
      color: inherit;
      cursor: pointer;
    }

    .remove:hover {
      background: var(--cx-hover-strong);
    }

    .add {
      cursor: pointer;
    }

    .add:hover:not(:disabled) {
      color: var(--cx-text);
    }

    .add cx-icon {
      color: var(--cx-text-faint);
    }

    :host-context([data-cx-skin='gnome']) .chip,
    :host-context([data-cx-skin='gnome']) .add {
      border: 0;
    }

    :host-context([data-cx-skin='gnome']) .add {
      background: var(--cx-hover-strong);
    }

    .metrics {
      max-height: min(420px, 60vh);
      overflow-y: auto;
    }
  `,
})
export class MetricChips {
  protected readonly data = inject(ComparisonData);
  protected readonly state = inject(ComparisonState);

  protected readonly maximum = MAXIMUM_METRICS;

  /** The metrics the comparison does not show yet. */
  protected readonly offered = computed(() => {
    const shown = new Set(this.state.metrics().map((key) => key.toLowerCase()));

    return this.data.catalog().filter((metric) => !shown.has(metric.key.toLowerCase()));
  });

  protected opacity(index: number): number {
    return CHIP_OPACITY[index] ?? 0.5;
  }
}
