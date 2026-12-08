import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

import { DeviationStrip } from './aggregation-model';

/**
 * The outlier rule drawn: how far each run's related metric lies from the median, against the band
 * the outlier percentage allows. A mark outside the band is an outlier.
 *
 * It repeats the table's deviation column as a picture, so to a screen reader it is one image with
 * a sentence; the table holds the numbers.
 */
@Component({
  selector: 'cx-aggregation-deviation',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'cx-aggregation-deviation' },
  template: `
    <div class="head">
      <p class="caption">Deviation of {{ metric() }} from the median</p>
      <span class="legend" aria-hidden="true">
        <span><i class="good"></i>within {{ percentage() }} %</span>
        <span><i class="bad"></i>outlier</span>
      </span>
    </div>
    <div class="track" role="img" [attr.aria-label]="summary()">
      <i class="band" [style.left.%]="strip().bandStart" [style.width.%]="strip().bandWidth"></i>
      <i class="median"></i>
      @for (mark of strip().marks; track mark.id) {
        <i class="mark" [class.bad]="mark.outlier" [style.left.%]="mark.at" [attr.title]="mark.label"></i>
      }
    </div>
    <div class="axis" aria-hidden="true">
      <span class="start">−{{ strip().reach }} %</span>
      <span [style.left.%]="strip().bandStart">−{{ percentage() }} %</span>
      <span style="left: 50%">{{ median() }}</span>
      <span [style.left.%]="strip().bandStart + strip().bandWidth">+{{ percentage() }} %</span>
      <span class="end">+{{ strip().reach }} %</span>
    </div>
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-3);
    }

    .head {
      display: flex;
      align-items: center;
      gap: var(--cx-space-4);
    }

    .caption {
      flex: 1;
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
    }

    .legend {
      display: flex;
      gap: var(--cx-space-6);
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
    }

    .legend i {
      display: inline-block;
      width: 10px;
      height: 3px;
      margin-right: 5px;
      border-radius: 2px;
      vertical-align: middle;
    }

    .legend .good {
      background: var(--cx-good);
    }

    .legend .bad {
      background: var(--cx-alert);
    }

    .track {
      position: relative;
      height: 30px;
      border-radius: var(--cx-radius-sm);
      background: var(--cx-bg-inset);
    }

    .band {
      position: absolute;
      top: 0;
      bottom: 0;
      border-right: 1px dashed var(--cx-good);
      border-left: 1px dashed var(--cx-good);
      background: var(--cx-good-bg);
    }

    .median {
      position: absolute;
      top: 4px;
      bottom: 4px;
      left: 50%;
      width: 1px;
      background: var(--cx-text-faint);
    }

    .mark {
      position: absolute;
      top: 10px;
      width: 10px;
      height: 10px;
      margin-left: -5px;
      border-radius: 50%;
      background: var(--cx-good);
      box-shadow: 0 0 0 2px var(--cx-bg-inset);
    }

    .mark.bad {
      background: var(--cx-alert);
    }

    .axis {
      position: relative;
      height: 14px;
      color: var(--cx-text-faint);
      font-size: var(--cx-text-10);
      font-variant-numeric: tabular-nums;
      white-space: nowrap;
    }

    .axis span {
      position: absolute;
      transform: translateX(-50%);
    }

    .axis .start {
      left: 0;
      transform: none;
    }

    .axis .end {
      right: 0;
      transform: none;
    }
  `,
})
export class AggregationDeviation {
  readonly strip = input.required<DeviationStrip>();

  /** The metric compared: "P1". */
  readonly metric = input.required<string>();

  /** The median, as the axis prints it: "98.9 fps". */
  readonly median = input.required<string>();

  readonly percentage = input.required<number>();

  protected readonly summary = computed(() => {
    const marks = this.strip().marks;
    const outliers = marks.filter((mark) => mark.outlier).length;
    const within = marks.length - outliers;

    return (
      `Deviation of ${this.metric()} from the median: ${within} run${within === 1 ? '' : 's'} within ` +
      `${this.percentage()} %, ${outliers} outlier${outliers === 1 ? '' : 's'}.`
    );
  });
}
