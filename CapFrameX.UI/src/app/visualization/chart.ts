import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  afterNextRender,
  effect,
  inject,
  input,
  output,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import uPlot from 'uplot';

import { Skin } from '../core/host/skin';
import { Theme } from '../core/theme/theme';
import { readChartColors, readToken } from './chart-colors';
import { ChartWindow, PlotBox, domainOf, normalizeWindow, sameWindow } from './chart-window';
import { XMark, drawMarks } from './x-marks';

/** One curve. */
export interface ChartSeries {
  readonly label: string;
  readonly values: Float64Array | readonly (number | null)[];

  /**
   * A colour token without its `--cx-` prefix - `series-3`, `alert`, `text-faint`. Without one the
   * curve takes the next colour of the series palette.
   */
  readonly color?: string;

  /** Dash and gap lengths in CSS pixels, for a line that marks rather than measures. */
  readonly dash?: readonly number[];

  /** Line width in CSS pixels. */
  readonly width?: number;

  /** A label written at the right end of the line, for a line that marks a limit. */
  readonly tag?: string;
}

/**
 * How the y axis is scaled.
 *
 * `zero` reads every value against zero, which is how a frame time is read; `fit` spends the whole
 * height on the values in view, which is how a small variation becomes visible.
 */
export type ChartYAxis = 'zero' | 'fit';

/** What to draw. */
export interface ChartData {
  /** The shared x axis. */
  readonly x: Float64Array | readonly number[];

  /** The curves, in palette order. */
  readonly series: readonly ChartSeries[];

  /** What the x axis measures, for the label. */
  readonly xLabel?: string;

  /** What the y axis measures. */
  readonly yLabel?: string;

  /**
   * The unit of the x axis, written after its last value ("60 s") instead of a label under it.
   * The compact form the analysis uses; `xLabel` is for a chart with room to spare.
   */
  readonly xUnit?: string;

  /** The unit of the y axis, written above it ("ms") instead of a label beside it. */
  readonly yUnit?: string;

  /** Places on the x axis to mark with a line behind the curves. */
  readonly marks?: readonly XMark[];
}

/** A single point worth pointing at. */
export interface ChartMarker {
  readonly x: number;
  readonly y: number;
  readonly label: string;
}

/**
 * A chart.
 *
 * uPlot on canvas, because the CapFrameX range is ten minutes at five hundred frames a second -
 * three hundred thousand points in one series - and an SVG chart stops being interactive long
 * before that.
 *
 * It is built and updated outside Angular's change detection: uPlot owns its canvas, and letting
 * the framework re-render around it would cost a full rebuild per frame during a zoom. What the
 * component does is hand it data, size and colours, and rebuild when those change.
 */
@Component({
  selector: 'cx-chart',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div #host class="plot"></div>

    @if (data().yUnit; as unit) {
      <span class="y-unit">{{ unit }}</span>
    }

    @if (markerAt(); as at) {
      <span class="marker-dot" [style.left.px]="at.left" [style.top.px]="at.top"></span>
      <span class="marker" [class.flip]="at.flip" [style.left.px]="at.left" [style.top.px]="at.top">
        {{ at.label }}
      </span>
    }

    @for (tag of tags(); track tag.text) {
      <span class="tag" [style.left.px]="tag.left" [style.top.px]="tag.top" [style.color]="tag.color">{{ tag.text }}</span>
    }

    @if (readout(); as readout) {
      <div class="readout" [class.flip]="readout.flip" [style.left.px]="readout.left" [style.top.px]="readout.top">
        <b>{{ readout.title }}</b>
        @for (line of readout.lines; track line.label) {
          <span class="line"><i [style.background]="line.color"></i>{{ line.label }}<em>{{ line.value }}</em></span>
        }
      </div>
    }
  `,
  styles: `
    :host {
      display: block;
      position: relative;
    }

    .plot {
      width: 100%;
      height: 100%;
    }

    .y-unit {
      position: absolute;
      top: -2px;
      left: 6px;
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
      pointer-events: none;
    }

    /*
     * uPlot's own stylesheet, inlined: the component owns its canvas, and a global import would
     * put chart rules in the initial bundle for every view that has no chart.
     */
    ::ng-deep .uplot,
    ::ng-deep .uplot * {
      box-sizing: border-box;
    }

    ::ng-deep .u-wrap {
      position: relative;
      user-select: none;
    }

    ::ng-deep .u-over,
    ::ng-deep .u-under {
      position: absolute;
    }

    ::ng-deep .u-under {
      overflow: hidden;
    }

    ::ng-deep .u-over {
      z-index: 1;
    }

    ::ng-deep .u-axis {
      position: absolute;
    }

    ::ng-deep .uplot canvas {
      display: block;
      position: relative;
      width: 100%;
      height: 100%;
    }

    ::ng-deep .u-select {
      position: absolute;
      background: var(--cx-bg-accent);
      opacity: 0.45;
      pointer-events: none;
    }

    /*
     * pointer-events on the crosshair is load-bearing, not cosmetic: the lines follow the pointer,
     * so without it they become the event target, and uPlot only accepts mouse events whose target
     * is its overlay. Dropping it disables drag-to-zoom outright.
     */
    ::ng-deep .u-cursor-x,
    ::ng-deep .u-cursor-y {
      position: absolute;
      left: 0;
      top: 0;
      border-right: 1px dashed var(--cx-line-strong);
      pointer-events: none;
      will-change: transform;
    }

    ::ng-deep .u-hz .u-cursor-x,
    ::ng-deep .u-vt .u-cursor-y {
      height: 100%;
    }

    ::ng-deep .u-hz .u-cursor-y,
    ::ng-deep .u-vt .u-cursor-x {
      width: 100%;
      border-right: 0;
      border-bottom: 1px dashed var(--cx-line-strong);
    }

    ::ng-deep .u-cursor-pt {
      position: absolute;
      border-radius: 50%;
      border: 1px solid;
      pointer-events: none;
      will-change: transform;
    }

    ::ng-deep .u-legend {
      display: none;
    }

    /* How uPlot hides the crosshair and the selection; without it they stay on screen for good. */
    ::ng-deep .u-axis.u-off,
    ::ng-deep .u-select.u-off,
    ::ng-deep .u-cursor-x.u-off,
    ::ng-deep .u-cursor-y.u-off,
    ::ng-deep .u-cursor-pt.u-off {
      display: none;
    }

    /* A dot on the peak with the label beside it, as the mockup draws it. */
    .marker-dot {
      position: absolute;
      width: 7px;
      height: 7px;
      margin: -3.5px 0 0 -3.5px;
      border-radius: 50%;
      background: var(--cx-alert);
      pointer-events: none;
    }

    .marker {
      position: absolute;
      transform: translate(7px, -50%);
      padding: 1px 6px;
      border-radius: var(--cx-radius);
      background: var(--cx-alert-bg);
      color: var(--cx-alert-text);
      font-size: var(--cx-text-11);
      pointer-events: none;
      white-space: nowrap;
    }

    .marker.flip {
      transform: translate(calc(-100% - 7px), -50%);
    }

    /* At the right end of a line that marks a limit, just above it. */
    .tag {
      position: absolute;
      transform: translate(-100%, calc(-100% - 3px));
      padding: 0 4px;
      border-radius: 3px;
      background: var(--cx-card-bg);
      font-size: var(--cx-text-10);
      pointer-events: none;
      white-space: nowrap;
    }

    /* What is under the pointer, beside it. */
    .readout {
      display: flex;
      position: absolute;
      flex-direction: column;
      gap: 2px;
      min-width: 132px;
      transform: translate(12px, 8px);
      padding: 6px 9px;
      border: 1px solid var(--cx-line-strong);
      border-radius: var(--cx-radius);
      background: var(--cx-bg-raised);
      box-shadow: var(--cx-popup-shadow);
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
      pointer-events: none;
      z-index: 2;
    }

    .readout.flip {
      transform: translate(calc(-100% - 12px), 8px);
    }

    .readout b {
      color: var(--cx-text);
      font-weight: var(--cx-weight-semibold);
    }

    .readout .line {
      display: flex;
      align-items: center;
      gap: 6px;
    }

    .readout i {
      width: 8px;
      height: 2px;
      border-radius: 1px;
    }

    .readout em {
      margin-left: auto;
      padding-left: 10px;
      color: var(--cx-text);
      font-style: normal;
      font-variant-numeric: tabular-nums;
      font-weight: var(--cx-weight-medium);
    }
  `,
})
export class Chart {
  /** What to draw. */
  readonly data = input.required<ChartData>();

  /** A point worth pointing at - the worst spike, usually. */
  readonly marker = input<ChartMarker | null>(null);

  /** How the y axis is scaled. */
  readonly yAxis = input<ChartYAxis>('zero');

  /** The stretch of the x axis on screen; `null` shows all of it. */
  readonly view = input<ChartWindow | null>(null);

  /** A stretch to mark: everything outside it is drawn washed out. */
  readonly range = input<ChartWindow | null>(null);

  /**
   * The user zoomed: a drag across the plot, or a double click that shows everything again
   * (`null`). Not emitted for a change of `view`, so a parent that binds both sees no echo.
   */
  readonly viewChange = output<ChartWindow | null>();

  /** Where the curves are drawn, so something under the chart can line up with them. */
  readonly plotBox = output<PlotBox>();

  private readonly host = viewChild.required<ElementRef<HTMLDivElement>>('host');
  private readonly theme = inject(Theme);
  private readonly skin = inject(Skin);

  /** Where to put the marker, once the plot knows where its points are. */
  protected readonly markerAt = signal<{ left: number; top: number; label: string; flip: boolean } | null>(null);

  /** The labels at the right ends of lines that carry one. */
  protected readonly tags = signal<readonly { left: number; top: number; text: string; color: string }[]>([]);

  /** What is under the pointer. */
  protected readonly readout = signal<Readout | null>(null);

  private plot: uPlot | null = null;
  private observer: ResizeObserver | null = null;
  private lastBox: PlotBox | null = null;

  /** Name of the mark left when a chart finishes drawing. Read by the chart gate. */
  static readonly DrawnMark = 'cx-chart-drawn';

  /** How long the last build took, in milliseconds. For the chart gate. */
  lastBuildMs = 0;

  constructor() {
    afterNextRender(() => {
      this.observe();
      this.build();
    });

    // Data, theme and skin all change what is on the canvas - a skin brings its own surfaces and
    // font - and none can be pushed into uPlot without rebuilding its scales, so all three go
    // through the same path.
    effect(() => {
      this.data();
      this.marker();
      this.yAxis();
      this.theme.effective();
      this.skin.name();

      if (this.plot) {
        this.build();
      }
    });

    // The view and the marked range change during a drag on the brush, many times a second: they
    // move the existing scale and repaint, and never rebuild.
    effect(() => {
      const view = this.view();

      if (this.plot) {
        this.applyView(this.plot, view);
      }
    });

    effect(() => {
      this.range();
      this.plot?.redraw(false);
    });

    inject(DestroyRef).onDestroy(() => {
      this.observer?.disconnect();
      this.plot?.destroy();
    });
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

    const started = performance.now();
    const data = this.data();
    const colors = readChartColors(element);
    const domain = domainOf(data.x);
    const yAxis = this.yAxis();

    const strokes = data.series.map((series, index) => {
      const palette = colors.series[index % colors.series.length];

      return series.color ? readToken(element, series.color, palette) : palette;
    });

    this.tags.set([]);
    this.readout.set(null);

    // Until uPlot reports itself ready, its scales are its own business: the first ones it sets
    // are the whole data range, and taking that for a zoom would throw away the view a caller
    // asked for.
    let ready = false;

    this.plot?.destroy();
    element.replaceChildren();

    const axis = {
      stroke: colors.axis,
      grid: { stroke: colors.grid, width: 1 },
      ticks: { stroke: colors.grid, width: 1 },
      font: `11px ${colors.font}`,
    };

    this.plot = new uPlot(
      {
        width,
        height,
        // The legend is the tile row above the chart; a second one inside it only takes space.
        legend: { show: false },
        // uPlot settles its geometry across the draw, not in the constructor, so the marker is
        // placed from its own hooks rather than from a measurement taken too early.
        hooks: {
          drawAxes: data.marks ? [(u) => drawMarks(u, data.marks!, colors)] : [],

          // After uPlot has put pixels on the canvas, not after its constructor returned: the
          // constructor schedules work, and a mark taken there reports a draw that has not
          // happened yet.
          draw: [
            (u) => {
              this.washOutsideRange(u, colors.wash);
              this.lastBuildMs = performance.now() - started;
              performance.mark(Chart.DrawnMark, {
                detail: {
                  points: data.x.length,
                  series: data.series.length,
                  buildMs: this.lastBuildMs,
                  yMin: u.scales['y']?.min,
                  yMax: u.scales['y']?.max,
                },
              });
            },
          ],
          ready: [
            (u) => {
              ready = true;
              this.applyView(u, untracked(this.view));
              this.placeLabels(strokes);
              this.reportPlotBox(u);
            },
          ],
          setCursor: [(u) => this.readAt(u, strokes)],
          setScale: [
            (u, key) => {
              this.placeLabels(strokes);

              if (ready && key === 'x') {
                this.reportView(u, domain);
              }
            },
          ],
          setSize: [
            (u) => {
              this.placeLabels(strokes);
              this.reportPlotBox(u);
            },
          ],
        },
        // No `cursor` option on purpose. uPlot merges it shallowly, so passing a partial
        // `drag` replaces the whole default object - and losing `dist: 0` alone makes
        // `rawDX >= drag.dist` false for every drag, which silently disables zooming. The
        // defaults are already x-only.
        scales: {
          // Seconds from the start of the capture, not a point in time: without this uPlot reads
          // the axis as unix timestamps and labels it 1/1/1970.
          x: { time: false },
          y: { range: yAxis === 'zero' ? zeroRange : fitRange },
        },
        axes: [
          {
            ...axis,
            label: data.xUnit ? undefined : data.xLabel,
            labelSize: data.xLabel && !data.xUnit ? 18 : 0,
            values: data.xUnit ? withUnitAtEnd(data.xUnit) : undefined,
          },
          {
            ...axis,
            label: data.yUnit ? undefined : data.yLabel,
            labelSize: data.yLabel && !data.yUnit ? 22 : 0,
            size: data.yUnit ? 44 : 48,
          },
        ],
        series: [
          {},
          ...data.series.map((series, index) => ({
            label: series.label,
            stroke: strokes[index],
            width: series.width ?? 1.2,
            dash: series.dash ? [...series.dash] : undefined,
            points: { show: false },
          })),
        ],
      },
      [toTyped(data.x), ...data.series.map((series) => toTyped(series.values))] as uPlot.AlignedData,
      element,
    );

  }

  /**
   * The chart as a PNG, as it is on screen: the curves, the axes and the zoom.
   *
   * On the surface the chart lies on, because uPlot's canvas is transparent and a transparent
   * picture pasted into a document of the other theme loses its axes. The marker and the labels
   * are DOM, not canvas, and are not in it. `null` before anything was drawn.
   */
  toPng(): Promise<Blob | null> {
    const plot = this.plot;

    if (!plot) {
      return Promise.resolve(null);
    }

    const source = plot.ctx.canvas;
    const canvas = document.createElement('canvas');
    const context = canvas.getContext('2d');

    canvas.width = source.width;
    canvas.height = source.height;

    if (!context) {
      return Promise.resolve(null);
    }

    context.fillStyle = readChartColors(this.host().nativeElement).wash;
    context.fillRect(0, 0, canvas.width, canvas.height);
    context.drawImage(source, 0, 0);

    return new Promise((resolve) => canvas.toBlob(resolve, 'image/png'));
  }

  /**
   * Moves the x scale to the view a caller asked for.
   *
   * Inside `batch`, which commits at once: uPlot otherwise applies a scale in a microtask, and the
   * hook that reports zooms would then compare against a view that has already moved on.
   */
  private applyView(plot: uPlot, view: ChartWindow | null): void {
    const domain = domainOf(this.data().x);
    const target = normalizeWindow(view, domain) ?? domain;

    if (!target || sameWindow(currentWindow(plot), target)) {
      return;
    }

    plot.batch(() => plot.setScale('x', { min: target.start, max: target.end }));
  }

  /** Tells the caller about a zoom that did not come from it. */
  private reportView(plot: uPlot, domain: ChartWindow | null): void {
    const shown = normalizeWindow(currentWindow(plot), domain);

    if (!sameWindow(shown, normalizeWindow(untracked(this.view), domain))) {
      this.viewChange.emit(shown);
    }
  }

  private reportPlotBox(plot: uPlot): void {
    const box = { left: plot.over.offsetLeft, width: plot.over.clientWidth };

    if (box.width > 0 && (this.lastBox?.left !== box.left || this.lastBox?.width !== box.width)) {
      this.lastBox = box;
      this.plotBox.emit(box);
    }
  }

  /** Washes out what lies outside the marked range, over the curves already drawn. */
  private washOutsideRange(plot: uPlot, wash: string): void {
    const range = untracked(this.range);

    if (!range) {
      return;
    }

    const { left, top, width, height } = plot.bbox;
    const from = Math.min(Math.max(plot.valToPos(range.start, 'x', true), left), left + width);
    const to = Math.min(Math.max(plot.valToPos(range.end, 'x', true), left), left + width);
    const context = plot.ctx;

    context.save();
    context.fillStyle = wash;
    context.globalAlpha = 0.62;
    context.fillRect(left, top, from - left, height);
    context.fillRect(to, top, left + width - to, height);
    context.restore();
  }

  /** The marker, and the tags at the right ends of lines that carry one. */
  private placeLabels(strokes: readonly string[]): void {
    this.placeMarker();

    const plot = this.plot;
    const data = this.data();
    const { min, max } = plot?.scales['x'] ?? {};
    const y = plot?.scales['y'];

    if (!plot || min === undefined || max === undefined || !y || y.min === undefined || y.max === undefined) {
      this.tags.set([]);

      return;
    }

    const last = lastIndexAtOrBefore(data.x, max);
    const tags: { left: number; top: number; text: string; color: string }[] = [];

    data.series.forEach((series, index) => {
      const value = last < 0 ? null : series.values[last];

      if (series.tag && value !== null && value !== undefined && value >= y.min! && value <= y.max!) {
        tags.push({
          left: plot.over.offsetLeft + plot.over.clientWidth - 4,
          top: plot.over.offsetTop + plot.valToPos(value, 'y'),
          text: series.tag,
          color: strokes[index],
        });
      }
    });

    this.tags.set(tags);
  }

  /** Fills the readout from uPlot's cursor: the x value and every curve's value at it. */
  private readAt(plot: uPlot, strokes: readonly string[]): void {
    const index = plot.cursor.idx;
    const left = plot.cursor.left ?? -1;

    if (index === null || index === undefined || left < 0) {
      this.readout.set(null);

      return;
    }

    const data = this.data();
    const xUnit = data.xUnit ? ` ${data.xUnit}` : '';
    const yUnit = data.yUnit ? ` ${data.yUnit}` : '';
    const lines = data.series.flatMap((series, at) => {
      const value = series.values[index];

      return value === null || value === undefined || !Number.isFinite(value)
        ? []
        : [{ label: series.label, value: `${value.toFixed(value >= 100 ? 1 : 2)}${yUnit}`, color: strokes[at] }];
    });

    this.readout.set({
      left: plot.over.offsetLeft + left,
      top: plot.over.offsetTop + (plot.cursor.top ?? 0),
      flip: left > plot.over.clientWidth - 160,
      title: `${Number(data.x[index]).toFixed(2)}${xUnit}`,
      lines,
    });
  }

  /**
   * Puts the marker over the point it names.
   *
   * In the DOM rather than on the canvas: it is a label with text in it, and text drawn on canvas
   * is text a screen reader cannot reach and a user cannot select.
   */
  private placeMarker(): void {
    const marker = this.marker();

    if (!this.plot || !marker) {
      this.markerAt.set(null);

      return;
    }

    const plot = this.plot;
    const { x, y } = plot.scales;

    // After a zoom the point can lie outside the visible range, and a position computed for it
    // then lands anywhere on the page.
    if (!within(marker.x, x.min, x.max) || !within(marker.y, y.min, y.max)) {
      this.markerAt.set(null);

      return;
    }

    // valToPos answers relative to the plotting area; the overlay sits exactly on it, so its
    // offset is what places that area inside the component, whatever the device pixel ratio.
    const offsetX = plot.valToPos(marker.x, 'x');
    const left = offsetX + plot.over.offsetLeft;
    const top = plot.valToPos(marker.y, 'y') + plot.over.offsetTop;

    // Beside the peak, like the mockup - flipped to the left where the label would run past the
    // plot's right edge.
    const flip = offsetX + MarkerLabelRoom > plot.over.clientWidth;

    this.markerAt.set({ left, top, label: marker.label, flip });
  }
}

/** What the readout beside the pointer shows. */
interface Readout {
  readonly left: number;
  readonly top: number;
  readonly flip: boolean;
  readonly title: string;
  readonly lines: readonly { label: string; value: string; color: string }[];
}

/** The last index whose x is at or before `value`, by bisection; the axis is sorted. */
export function lastIndexAtOrBefore(x: ArrayLike<number>, value: number): number {
  let low = 0;
  let high = x.length - 1;
  let found = -1;

  while (low <= high) {
    const middle = (low + high) >> 1;

    if (x[middle] <= value) {
      found = middle;
      low = middle + 1;
    } else {
      high = middle - 1;
    }
  }

  return found;
}

/** Width reserved right of a marker for its label, in CSS pixels; room for "1234 ms spike". */
const MarkerLabelRoom = 96;

/** Frame times and frame rates are read against zero, with a little room above the highest. */
function zeroRange(_: uPlot, min: number, max: number): uPlot.Range.MinMax {
  return [Math.min(0, min), max > 0 ? max * 1.04 : 1];
}

/** The values in view, using the whole height, with a margin so no curve touches the frame. */
function fitRange(_: uPlot, min: number, max: number): uPlot.Range.MinMax {
  if (!Number.isFinite(min) || !Number.isFinite(max)) {
    return [0, 1];
  }

  const margin = (max - min) * 0.08 || Math.abs(max) * 0.05 || 1;

  return [min - margin, max + margin];
}

/** Axis values as uPlot writes them, with the unit after the last one: "0 10 20 … 60 s". */
function withUnitAtEnd(unit: string): (plot: uPlot, splits: number[]) => string[] {
  return (_, splits) => {
    const step = splits.length > 1 ? Math.abs(splits[1] - splits[0]) : 1;
    const digits = step >= 1 ? 0 : Math.min(3, Math.ceil(-Math.log10(step)));

    return splits.map((value, index) => (index === splits.length - 1 ? `${value.toFixed(digits)} ${unit}` : value.toFixed(digits)));
  };
}

function currentWindow(plot: uPlot): ChartWindow | null {
  const { min, max } = plot.scales['x'];

  return min !== undefined && max !== undefined && max > min ? { start: min, end: max } : null;
}

function within(value: number, min: number | undefined, max: number | undefined): boolean {
  return min !== undefined && max !== undefined && value >= min && value <= max;
}

function toTyped(values: Float64Array | readonly (number | null)[]): Float64Array | (number | null)[] {
  return values instanceof Float64Array ? values : [...values];
}
