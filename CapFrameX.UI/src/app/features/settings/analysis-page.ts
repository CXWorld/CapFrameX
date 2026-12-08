import { ChangeDetectionStrategy, Component, inject } from '@angular/core';

import { AnalysisSettingsDto } from '../../data-access/contracts';
import { Card } from '../../ui/card/card';
import { Segmented, SegmentedOption } from '../../ui/segmented/segmented';
import { SettingRow } from '../../ui/setting-row/setting-row';
import { SETTINGS_PAGE_STYLES } from './settings-pages';
import { SettingsPageHeader } from './settings-page-header';
import { SettingsStore } from './settings-store';

/** The analysis settings this page edits as numbers. */
type NumberField = 'stutteringFactor' | 'stutteringThreshold' | 'movingAverageWindowSize' | 'intervalAverageWindowTime' | 'fpsValuesRoundingDigits';

/** What "Reset this page" puts back: what is on the page, and not the tiles, which the analysis view chooses. */
const ON_THIS_PAGE = [
  'stutteringFactor',
  'stutteringThreshold',
  'movingAverageWindowSize',
  'intervalAverageWindowTime',
  'fpsValuesRoundingDigits',
  'outlierMethod',
  'lShapeMetric',
] as const satisfies readonly (keyof AnalysisSettingsDto)[];

/**
 * The service implements two ways of removing outliers; the 1.x provider's others return the
 * frames unchanged, and the service refuses them by name.
 */
const OUTLIERS: readonly SegmentedOption[] = [
  { id: 'None', label: 'None' },
  { id: 'DeciPercentile', label: 'Deci-percentile' },
];

const L_SHAPES: readonly SegmentedOption[] = [
  { id: 'Frametimes', label: 'Frame times' },
  { id: 'FPS', label: 'FPS' },
];

/**
 * Analysis: the options every analysis is computed with.
 *
 * A number is sent when the field is left, checked by the service as a whole and answered with
 * what the settings now are. A value it refuses is put back in the field, and the error surface
 * says why.
 */
@Component({
  selector: 'cx-analysis-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Card, Segmented, SettingRow, SettingsPageHeader],
  host: { class: 'cx-settings-page' },
  template: `
    <cx-settings-page-header pageId="analysis" [canReset]="store.defaults() !== null" (resetPage)="reset()" />

    @if (store.settings()?.analysis; as analysis) {
      <div class="cards">
        <cx-card heading="Frame pacing">
          <cx-setting-row name="Stuttering factor" hint="How far above its local average a frame counts as a stutter.">
            <input
              type="number"
              step="0.1"
              min="1.1"
              aria-label="Stuttering factor"
              [value]="analysis.stutteringFactor"
              (change)="saveNumber('stutteringFactor', $event)"
            />
          </cx-setting-row>
          <cx-setting-row name="Low FPS threshold" hint="Frame rate below which a frame counts as low FPS.">
            <input
              type="number"
              step="1"
              min="1"
              aria-label="Low FPS threshold"
              [value]="analysis.stutteringThreshold"
              (change)="saveNumber('stutteringThreshold', $event)"
            />
            <span class="unit">fps</span>
          </cx-setting-row>
        </cx-card>

        <cx-card heading="Averages">
          <cx-setting-row name="Moving average" hint="Frames the moving average spans.">
            <input
              type="number"
              step="1"
              min="1"
              aria-label="Moving average"
              [value]="analysis.movingAverageWindowSize"
              (change)="saveNumber('movingAverageWindowSize', $event)"
            />
            <span class="unit">frames</span>
          </cx-setting-row>
          <cx-setting-row name="Time window" hint="The span of the average over time.">
            <input
              type="number"
              step="50"
              min="1"
              aria-label="Time window"
              [value]="analysis.intervalAverageWindowTime"
              (change)="saveNumber('intervalAverageWindowTime', $event)"
            />
            <span class="unit">ms</span>
          </cx-setting-row>
        </cx-card>

        <cx-card heading="Values">
          <cx-setting-row
            name="Decimal places"
            hint="Of every frame rate. A change re-reads every record, so the list and the open record agree."
          >
            <input
              type="number"
              step="1"
              min="0"
              max="15"
              aria-label="Decimal places"
              [value]="analysis.fpsValuesRoundingDigits"
              (change)="saveNumber('fpsValuesRoundingDigits', $event)"
            />
          </cx-setting-row>
          <cx-setting-row name="Outliers" hint="Whether the slowest frames are left out of every analysis.">
            <cx-segmented
              [options]="outliers"
              [selected]="analysis.outlierMethod"
              label="Outliers"
              (selectedChange)="save({ outlierMethod: $event })"
            />
          </cx-setting-row>
          <cx-setting-row name="L-shape" hint="What the L-shape is drawn over.">
            <cx-segmented
              [options]="lShapes"
              [selected]="analysis.lShapeMetric"
              label="L-shape"
              (selectedChange)="save({ lShapeMetric: $event })"
            />
          </cx-setting-row>
        </cx-card>
      </div>
    }
  `,
  styles: [
    SETTINGS_PAGE_STYLES,
    `
    input {
      width: 92px;
      text-align: right;
    }

    .unit {
      min-width: 38px;
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
    }
  `,
  ],
})
export class AnalysisPage {
  protected readonly store = inject(SettingsStore);
  protected readonly outliers = OUTLIERS;
  protected readonly lShapes = L_SHAPES;

  protected save(patch: Partial<AnalysisSettingsDto>): void {
    void this.store.save({ analysis: patch }).catch(() => undefined);
  }

  protected async saveNumber(field: NumberField, event: Event): Promise<void> {
    const input = event.target as HTMLInputElement;
    const parsed = Number(input.value);
    const current = this.store.settings()?.analysis[field];

    try {
      if (!input.value || !Number.isFinite(parsed)) {
        throw new Error('not a number');
      }

      await this.store.save({ analysis: { [field]: parsed } });
    } catch {
      // The service kept what it had; so does the field.
      input.value = current === undefined ? '' : String(current);
    }
  }

  protected async reset(): Promise<void> {
    const defaults = this.store.defaults()?.analysis;

    if (defaults) {
      const patch: Partial<AnalysisSettingsDto> = {};

      for (const field of ON_THIS_PAGE) {
        Object.assign(patch, { [field]: defaults[field] });
      }

      await this.store.save({ analysis: patch }).catch(() => undefined);
    }
  }
}
