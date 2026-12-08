import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  afterNextRender,
  effect,
  inject,
  input,
  untracked,
  viewChild,
} from '@angular/core';
import uPlot from 'uplot';

import { Skin } from '../core/host/skin';
import { Theme } from '../core/theme/theme';
import { readChartColors } from './chart-colors';

/** What a live chart draws. */
export interface LiveChartSeries {
  /** Seconds from the left edge. */
  readonly x: Float64Array;
  /** Frame times, in milliseconds. */
  readonly frameTimes: Float64Array;
  /** Their moving average. */
  readonly movingAverage: Float64Array;
  /** Where "now" is on x; a line is drawn there. */
  readonly now: number;
  /** The x range shown. */
  readonly min: number;
  readonly max: number;
}

/**
 * A frame time chart that moves: the frames of the target as they arrive, their moving average and
 * a line at "now".
 *
 * Beside the analysis chart (`chart.ts`) rather than an option of it, because the two are built for
 * opposite things. The analysis chart is rebuilt whenever its data changes, which suits a capture
 * that is opened once and zoomed; this one takes a new batch fifteen times a second, so it builds
 * its plot once and only hands it new data (`setData`). It rebuilds for what does change the plot:
 * a theme, a skin, its size.
 */
@Component({
  selector: 'cx-live-chart',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'cx-live-chart' },
  template: `<div #host class="plot"></div>`,
  styles: `
    :host {
      display: block;
      position: relative;
      min-height: 0;
    }

    .plot {
      position: absolute;
      inset: 0;
    }

    ::ng-deep .cx-live-chart .uplot,
    ::ng-deep .cx-live-chart .uplot * {
      box-sizing: border-box;
    }

    ::ng-deep .cx-live-chart .u-wrap {
      position: relative;
      user-select: none;
    }

    ::ng-deep .cx-live-chart .u-over,
    ::ng-deep .cx-live-chart .u-under {
      position: absolute;
    }

    ::ng-deep .cx-live-chart .u-axis {
      position: absolute;
    }

    ::ng-deep .cx-live-chart canvas {
      display: block;
      position: relative;
      width: 100%;
      height: 100%;
    }

    ::ng-deep .cx-live-chart .u-legend,
    ::ng-deep .cx-live-chart .u-cursor-x,
    ::ng-deep .cx-live-chart .u-cursor-y,
    ::ng-deep .cx-live-chart .u-cursor-pt,
    ::ng-deep .cx-live-chart .u-select {
      display: none;
    }
  `,
})
export class LiveChart {
  /** What to draw; nothing draws an empty plot. */
  readonly data = input<LiveChartSeries | null>(null);

  /** Without axes: a strip, as the compact capture window shows it. */
  readonly bare = input(false);

  private readonly host = viewChild.required<ElementRef<HTMLDivElement>>('host');
  private readonly theme = inject(Theme);
  private readonly skin = inject(Skin);

  private plot: uPlot | null = null;
  private observer: ResizeObserver | null = null;
  private frame = 0;
  private now = 0;

  /** Batches drawn so far, for tests. */
  drawn = 0;

  constructor() {
    afterNextRender(() => {
      this.build();

      this.observer = new ResizeObserver(() => {
        const { width, height } = this.host().nativeElement.getBoundingClientRect();

        if (this.plot && width > 0 && height > 0) {
          this.plot.setSize({ width, height });
        } else if (!this.plot) {
          this.build();
        }
      });

      this.observer.observe(this.host().nativeElement);
    });

    // A theme or a skin brings other colours and another font: rebuilt, not updated.
    effect(() => {
      this.theme.effective();
      this.skin.name();

      untracked(() => {
        if (this.plot) {
          this.build();
        }
      });
    });

    // New data is drawn on the next animation frame, so batches that arrive together cost one draw.
    effect(() => {
      this.data();

      untracked(() => {
        if (this.plot && this.frame === 0) {
          this.frame = requestAnimationFrame(() => {
            this.frame = 0;
            this.update();
          });
        }
      });
    });

    inject(DestroyRef).onDestroy(() => {
      cancelAnimationFrame(this.frame);
      this.observer?.disconnect();
      this.plot?.destroy();
    });
  }

  private update(): void {
    const data = this.data();

    if (!this.plot) {
      return;
    }

    this.now = data?.now ?? Number.NaN;
    this.plot.batch(() => {
      this.plot!.setData(this.aligned(data), false);
      this.plot!.setScale('x', { min: data?.min ?? 0, max: data?.max ?? 20 });
    });
    this.drawn++;
  }

  private aligned(data: LiveChartSeries | null): uPlot.AlignedData {
    return data ? [data.x, data.frameTimes, data.movingAverage] : [[], [], []];
  }

  private build(): void {
    const element = this.host().nativeElement;
    const { width, height } = element.getBoundingClientRect();

    if (width === 0 || height === 0) {
      return;
    }

    const colors = readChartColors(element);
    const style = getComputedStyle(element);
    const text = style.getPropertyValue('--cx-text').trim() || '#888888';
    const line = colors.series[0];
    const axis = {
      stroke: colors.axis,
      grid: { stroke: colors.grid, width: 1 },
      ticks: { stroke: colors.grid, width: 1 },
      font: `11px ${colors.font}`,
    };

    this.plot?.destroy();
    element.replaceChildren();

    const data = this.data();
    this.now = data?.now ?? Number.NaN;

    this.plot = new uPlot(
      {
        width,
        height,
        legend: { show: false },
        cursor: { show: false },
        scales: {
          x: { time: false, auto: false, min: data?.min ?? 0, max: data?.max ?? 20 },
          // Frame times read against zero, with a little room above the highest so a spike is seen whole.
          y: { range: (_plot, _min, max) => [0, niceCeiling(Math.max(max, 1) * 1.15)] },
        },
        padding: this.bare() ? [2, 0, 2, 0] : undefined,
        axes: this.bare() ? [{ show: false }, { show: false }] : [
          // Whole seconds only: a capture is read in seconds, and "2.5 s" between "0 s" and "5 s"
          // reads like a tick that matters.
          { ...axis, incrs: [1, 2, 5, 10, 15, 30, 60, 120, 300, 600], values: (_plot, splits) => splits.map((value) => `${value} s`) },
          { ...axis, size: 40, label: 'ms', labelSize: 14, labelFont: `11px ${colors.font}` },
        ],
        series: [
          {},
          {
            label: 'Frame time',
            stroke: line,
            width: 1.2,
            points: { show: false },
            fill: (plot) => gradient(plot, line),
          },
          {
            label: 'Moving average',
            stroke: withAlpha(text, 0.55),
            width: 1.4,
            points: { show: false },
          },
        ],
        hooks: {
          draw: [(plot) => this.drawNow(plot, colors.alert)],
        },
      },
      this.aligned(data),
      element,
    );
  }

  /** The line at "now", over the plot. */
  private drawNow(plot: uPlot, color: string): void {
    if (!Number.isFinite(this.now)) {
      return;
    }

    const x = plot.valToPos(this.now, 'x', true);
    const { top, height, left, width } = plot.bbox;

    if (x < left || x > left + width) {
      return;
    }

    const context = plot.ctx;
    context.save();
    context.strokeStyle = color;
    context.lineWidth = Math.max(1, devicePixelRatio);
    context.beginPath();
    context.moveTo(Math.round(x) + 0.5, top);
    context.lineTo(Math.round(x) + 0.5, top + height);
    context.stroke();
    context.restore();
  }
}

/** The next round value above a number, for an axis that ends on a label. */
function niceCeiling(value: number): number {
  const power = Math.pow(10, Math.floor(Math.log10(value)));

  for (const step of [1, 1.2, 1.5, 2, 2.5, 3, 4, 5, 6, 8, 10]) {
    if (step * power >= value) {
      return step * power;
    }
  }

  return 10 * power;
}

/** A fill that fades from the line's colour to nothing, as the mockup draws the area. */
function gradient(plot: uPlot, color: string): CanvasGradient | string {
  const { top, height } = plot.bbox;

  if (!Number.isFinite(top) || height <= 0) {
    return withAlpha(color, 0.15);
  }

  const fill = plot.ctx.createLinearGradient(0, top, 0, top + height);
  fill.addColorStop(0, withAlpha(color, 0.32));
  fill.addColorStop(1, withAlpha(color, 0.02));

  return fill;
}

/** A colour of the token layer with another opacity; anything not written as hex stays as it is. */
function withAlpha(color: string, alpha: number): string {
  const hex = /^#([0-9a-f]{6})$/i.exec(color.trim());

  if (!hex) {
    return color;
  }

  const value = Number.parseInt(hex[1], 16);

  return `rgb(${(value >> 16) & 255} ${(value >> 8) & 255} ${value & 255} / ${alpha})`;
}
