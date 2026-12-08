import { ChangeDetectionStrategy, Component, inject } from '@angular/core';

import { Segmented, SegmentedOption } from '../../ui/segmented/segmented';
import { ComparisonData } from './comparison-data';
import { ComparisonState, CurveKind } from './comparison-state';

const CURVES: readonly SegmentedOption[] = [
  { id: 'frametimes', label: 'Frame times' },
  { id: 'fps', label: 'FPS' },
];

/**
 * Beside the tabs while the chart over time is open: frame times or frame rate, and the button
 * that cuts every capture to the seconds on screen - 1.x's range slider, which applies one range
 * to every capture of a comparison.
 */
@Component({
  selector: 'cx-curve-tools',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Segmented],
  host: { class: 'cx-curve-tools' },
  template: `
    <cx-segmented
      label="What the chart shows"
      [options]="curves"
      [selected]="state.curve()"
      (selectedChange)="state.curve.set(asCurve($event))"
    />
    <button
      type="button"
      class="cx-button"
      [disabled]="!data.viewIsNewRange()"
      title="Compute every number of every capture for the seconds on screen"
      (click)="data.setRangeFromView()"
    >
      Set as range
    </button>
  `,
  styles: `
    :host {
      display: flex;
      align-items: center;
      gap: var(--cx-space-4);
    }

    .cx-button {
      height: 26px;
      font-size: 11.5px;
    }
  `,
})
export class CurveTools {
  protected readonly data = inject(ComparisonData);
  protected readonly state = inject(ComparisonState);

  protected readonly curves = CURVES;

  /** Typed for the template, whose output carries a plain string. */
  protected asCurve(id: string): CurveKind {
    return id as CurveKind;
  }
}
