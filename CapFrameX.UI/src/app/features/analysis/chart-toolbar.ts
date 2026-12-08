import { CdkMenu, CdkMenuGroup, CdkMenuItemRadio, CdkMenuTrigger } from '@angular/cdk/menu';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { Icon } from '../../ui/icon/icon';
import { Switch } from '../../ui/switch/switch';
import { AnalysisStore } from './analysis-store';
import { SeriesStore } from './series-store';

/**
 * What the chart draws besides its curve, at the end of the tab row as the mockup has it.
 *
 * The moving average and the stutter threshold belong to the frame time chart and show only on its
 * tab; the y scale belongs to every curve over time. None of them changes a number.
 */
@Component({
  selector: 'cx-chart-toolbar',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CdkMenu, CdkMenuGroup, CdkMenuItemRadio, CdkMenuTrigger, Icon, Switch],
  host: { class: 'cx-chart-toolbar' },
  template: `
    @if (series.tab() === 'frametimes') {
      <!-- The switch is named for a screen reader; the text beside it is the same name, for the eye. -->
      <span class="option">
        <cx-switch label="Moving average" [(checked)]="series.movingAverage" />
        <span aria-hidden="true">Moving average</span>
      </span>
      <span class="option">
        <cx-switch label="Stutter threshold" [(checked)]="series.stutterLine" />
        <span aria-hidden="true">Stutter threshold</span>
      </span>
    }

    @if (series.tab() === 'inputlag' && inputLag(); as lag) {
      <span
        class="estimate"
        title="CapFrameX 1.x's estimate from present and display times, averaged over the analysed frames; without an offset for the input device"
      >
        Estimate {{ lag.expectedMs.toFixed(1) }} ms
        <span class="bounds">{{ lag.lowerBoundMs.toFixed(1) }}–{{ lag.upperBoundMs.toFixed(1) }} ms</span>
      </span>
    }

    @if (series.overTime()) {
      <button
        type="button"
        class="scale"
        [cdkMenuTriggerFor]="scales"
        [attr.aria-label]="'Y: ' + scaleLabel() + ', scale of the y axis'"
      >
        Y: {{ scaleLabel() }}
        <cx-icon name="chevron-down" [size]="13" />
      </button>
    }

    <ng-template #scales>
      <div class="cx-menu" cdkMenu>
        <div class="cx-menu-label">Y axis</div>
        <div cdkMenuGroup>
          <button
            type="button"
            class="cx-menu-item"
            cdkMenuItemRadio
            [cdkMenuItemChecked]="series.yScale() === 'full'"
            (cdkMenuItemTriggered)="series.yScale.set('full')"
          >
            Full, from zero
          </button>
          <button
            type="button"
            class="cx-menu-item"
            cdkMenuItemRadio
            [cdkMenuItemChecked]="series.yScale() === 'fit'"
            (cdkMenuItemTriggered)="series.yScale.set('fit')"
          >
            Fit to the curve in view
          </button>
        </div>
      </div>
    </ng-template>
  `,
  styles: `
    :host {
      display: flex;
      align-items: center;
      gap: var(--cx-space-5);
    }

    .option {
      display: inline-flex;
      align-items: center;
      gap: 7px;
      color: var(--cx-text-muted);
      font-size: 11.5px;
      white-space: nowrap;
    }

    .estimate {
      color: var(--cx-text);
      font-size: 11.5px;
      font-variant-numeric: tabular-nums;
      white-space: nowrap;
    }

    .bounds {
      margin-left: 4px;
      color: var(--cx-text-faint);
    }

    .scale {
      display: inline-flex;
      align-items: center;
      gap: 6px;
      height: 26px;
      padding: 0 8px;
      border: 1px solid var(--cx-field-border);
      border-bottom-color: var(--cx-field-edge);
      border-radius: var(--cx-field-radius);
      background: var(--cx-field-bg);
      color: var(--cx-text);
      font-size: 11.5px;
      white-space: nowrap;
      cursor: pointer;
    }

    .scale cx-icon {
      color: var(--cx-text-faint);
    }
  `,
})
export class ChartToolbar {
  protected readonly series = inject(SeriesStore);
  private readonly store = inject(AnalysisStore);

  /** 1.x's input lag estimate over the analysed frames, for the Input lag tab. */
  protected readonly inputLag = computed(() => this.store.analysis()?.inputLag ?? null);

  protected readonly scaleLabel = computed(() => (this.series.yScale() === 'full' ? 'Full' : 'Fit'));
}
