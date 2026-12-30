import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  afterNextRender,
  computed,
  effect,
  inject,
  input,
  untracked,
  viewChild,
} from '@angular/core';
import uPlot from 'uplot';

import { Skin } from '../../core/host/skin';
import { Theme } from '../../core/theme/theme';
import { readChartColors } from '../../visualization/chart-colors';
import { AxisRange, steadyRange } from './steady-range';

/** One line of a live chart. */
export interface SensorChartLine {
  readonly label: string;
  /** The token of its colour, such as `--cx-series-1`. */
  readonly color: string;
  readonly values: readonly (number | null)[];
}

/**
 * A chart of sensor readings over the window, the newest at the right edge.
 *
 * Its own component rather than the analysis chart (`visualization/chart.ts`): that one rebuilds
 * uPlot whenever its data changes, which is right for a capture opened once and wrong for a series
 * that grows every second. This one builds the plot when its lines, the theme or the skin change,
 * and hands every new reading to `setData`.
 *
 * The x axis counts seconds into the window, so it reads 0 to 120 for two minutes whatever the
 * clock says; a history shorter than the window starts part of the way along. The y axis stays where
 * it is while the lines fit (`steady-range.ts`), so the curve moves and not the paper under it.
 */
@Component({
  selector: 'cx-sensor-chart',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div #host class="plot"></div>
    @if (unit()) {
      <span class="unit">{{ unit() }}</span>
    }
  `,
  styles: `
    :host {
      display: block;
      position: relative;
      min-height: 0;
    }

    .plot {
      width: 100%;
      height: 100%;
    }

    .unit {
      position: absolute;
      top: 2px;
      left: 52px;
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
      pointer-events: none;
    }

    ::ng-deep cx-sensor-chart .uplot,
    ::ng-deep cx-sensor-chart .uplot * {
      box-sizing: border-box;
    }

    ::ng-deep cx-sensor-chart .u-wrap {
      position: relative;
      user-select: none;
    }

    ::ng-deep cx-sensor-chart .u-over,
    ::ng-deep cx-sensor-chart .u-under {
      position: absolute;
    }

    ::ng-deep cx-sensor-chart .u-axis {
      position: absolute;
    }

    ::ng-deep cx-sensor-chart .uplot canvas {
      display: block;
      position: relative;
      width: 100%;
      height: 100%;
    }

    ::ng-deep cx-sensor-chart .u-legend,
    ::ng-deep cx-sensor-chart .u-cursor-x,
    ::ng-deep cx-sensor-chart .u-cursor-y,
    ::ng-deep cx-sensor-chart .u-cursor-pt,
    ::ng-deep cx-sensor-chart .u-select {
      display: none;
    }
  `,
})
export class SensorChart {
  /** When each reading was taken, in milliseconds since the Unix epoch. */
  readonly times = input.required<readonly number[]>();

  /** The lines, each with one value per time. */
  readonly lines = input.required<readonly SensorChartLine[]>();

  /** How many seconds the x axis spans. */
  readonly windowSeconds = input.required<number>();

  /** What the y axis measures, written in its corner. */
  readonly unit = input('');

  /** Whether the y axis starts at zero: power does, temperatures read better without. */
  readonly zeroBased = input(false);

  /** The least the y axis spans, in its unit. */
  readonly minimumSpan = input(5);

  /** Whether the first line has a tinted area under it, as the power chart in the mockup does. */
  readonly fillFirst = input(false);

  private readonly host = viewChild.required<ElementRef<HTMLDivElement>>('host');
  private readonly theme = inject(Theme);
  private readonly skin = inject(Skin);

  private plot: uPlot | null = null;
  private observer: ResizeObserver | null = null;

  /** The y axis as it was drawn last, and the window it was drawn for: another window starts anew. */
  private range: AxisRange | null = null;
  private rangeWindow = 0;

  /** What makes the plot rebuild: the lines' names and colours, not their values. */
  private readonly shape = computed(() =>
    this.lines()
      .map((line) => `${line.label}:${line.color}`)
      .join('|'),
  );

  constructor() {
    afterNextRender(() => {
      this.observe();
      this.build();
    });

    effect(() => {
      this.shape();
      this.zeroBased();
      this.fillFirst();
      this.theme.effective();
      this.skin.name();

      untracked(() => this.plot && this.build());
    });

    effect(() => {
      const data = this.data();

      untracked(() => {
        if (this.plot) {
          this.plot.setData(data);
        }
      });
    });

    inject(DestroyRef).onDestroy(() => {
      this.observer?.disconnect();
      this.plot?.destroy();
    });
  }

  /** The readings on the window's axis. */
  private readonly data = computed<uPlot.AlignedData>(() => {
    const times = this.times();
    const window = this.windowSeconds();
    const end = times.at(-1) ?? 0;
    const x = times.map((time) => window - (end - time) / 1000);

    return [x, ...this.lines().map((line) => [...line.values] as (number | null)[])] as uPlot.AlignedData;
  });

  /** The y axis for what is drawn next; uPlot gives no ends while there is no reading. */
  private rangeFor(minimum: number | null, maximum: number | null): AxisRange {
    if (minimum === null || maximum === null) {
      return this.range ?? [0, this.minimumSpan()];
    }

    const window = this.windowSeconds();
    const previous = this.rangeWindow === window ? this.range : null;

    this.rangeWindow = window;
    this.range = steadyRange(previous, minimum, maximum, { zeroBased: this.zeroBased(), minimumSpan: this.minimumSpan() });

    return this.range;
  }

  private observe(): void {
    const element = this.host().nativeElement;

    this.observer = new ResizeObserver(() => {
      const { width, height } = element.getBoundingClientRect();

      if (this.plot && width > 0 && height > 0) {
        this.plot.setSize({ width, height });
      }
    });

    this.observer.observe(element);
  }

  private build(): void {
    const element = this.host().nativeElement;
    const { width, height } = element.getBoundingClientRect();

    if (width === 0 || height === 0) {
      return;
    }

    const colors = readChartColors(element);
    const style = getComputedStyle(element);
    const color = (token: string) => style.getPropertyValue(token).trim() || colors.series[0];

    this.plot?.destroy();
    element.replaceChildren();

    const axis = {
      stroke: colors.axis,
      grid: { stroke: colors.grid, width: 1 },
      ticks: { show: false },
      font: `11px ${colors.font}`,
    };

    this.plot = new uPlot(
      {
        width,
        height,
        legend: { show: false },
        cursor: { show: false },
        scales: {
          x: { time: false, range: () => [0, this.windowSeconds()] },
          y: {
            range: (_, min, max) => [...this.rangeFor(min, max)],
          },
        },
        axes: [
          {
            ...axis,
            size: 22,
            values: (_, splits) => splits.map((value, index) => (index === splits.length - 1 ? `${value} s` : `${value}`)),
          },
          // The steps the axis ends on (`steady-range.ts`), so its ends are among its numbers.
          { ...axis, size: 40, space: 22, incrs: [1, 2, 5, 10, 20, 50, 100, 200, 500, 1000, 2000, 5000] },
        ],
        series: [
          {},
          ...this.lines().map((line, index) => {
            const stroke = color(line.color);

            return {
              label: line.label,
              stroke,
              width: 1.3,
              points: { show: false },
              fill: index === 0 && this.fillFirst() ? tint(stroke) : undefined,
            };
          }),
        ],
      },
      this.data(),
      element,
    );
  }
}

/** A colour made translucent for an area fill; a colour it cannot read stays as it is. */
function tint(color: string): string {
  return /^#[0-9a-f]{6}$/i.test(color) ? `${color}2e` : color;
}
