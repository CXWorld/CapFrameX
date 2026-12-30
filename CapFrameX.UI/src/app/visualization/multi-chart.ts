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
import { ChartWindow, PlotBox, normalizeWindow, sameWindow } from './chart-window';
import { domainOfAll, foldColumns, lastIndexAtOrBefore, wrapLegend } from './multi-chart-geometry';
import { XMark, drawMarks } from './x-marks';

/** The width of a curve, in CSS pixels, as cx-chart draws its lines. */
const LINE_WIDTH = 1.2;

/** One curve, on an x axis of its own. */
export interface MultiChartSeries {
  readonly label: string;

  /** Its x values, ascending. */
  readonly x: Float64Array;

  /** Its y values, one per x value. */
  readonly y: Float64Array;

  /** A colour token without its `--cx-` prefix; the next of the series palette without one. */
  readonly color?: string;
}

/** What to draw. */
export interface MultiChartData {
  readonly series: readonly MultiChartSeries[];

  /** The unit of the x axis, written after its last value ("60 s"). */
  readonly xUnit?: string;

  /** The unit of the y axis, written above it ("ms"). */
  readonly yUnit?: string;

  /** Digits of a value in the readout; by size where not given. */
  readonly digits?: number;

  /** Places on the x axis to mark with a line behind the curves. */
  readonly marks?: readonly XMark[];
}

/**
 * Several curves in one chart, each on an x axis of its own.
 *
 * `cx-chart` draws curves that share one x axis, as the curves of one capture do. Captures of a
 * comparison do not: each has its own frame times at its own instants, and joining them onto one
 * axis would make every curve as long as all of them together, mostly gaps - eight captures of a
 * hundred thousand frames would be eight curves of eight hundred thousand points. uPlot's second
 * data mode takes a pair of arrays per curve instead, which is what this is built on.
 *
 * Otherwise it is `cx-chart`'s twin, and deliberately so: canvas, built and updated outside
 * Angular's change detection, a drag across the plot zooms and a double click shows all of it, the
 * view and a marked range can be set from outside, the colours come from the tokens and follow a
 * theme or a skin. What is under the pointer is read from each curve by bisection, so a readout
 * costs eight searches, not a pass over the data.
 *
 * It leaves `cx-multi-chart-drawn` in the performance timeline after every draw, with the points
 * and curves drawn and how long the build took - what the comparison's chart gate reads.
 */
@Component({
  selector: 'cx-multi-chart',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div #host class="plot"></div>

    @if (data().yUnit; as unit) {
      <span class="y-unit">{{ unit }}</span>
    }

    @if (readout(); as readout) {
      <div class="readout" [class.flip]="readout.flip" [style.left.px]="readout.left" [style.top.px]="readout.top">
        <b>{{ readout.title }}</b>
        @for (line of readout.lines; track $index) {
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
     * uPlot's stylesheet, as cx-chart inlines it: a component's styles reach the page only while
     * the component exists, and a page with only this chart on it has no cx-chart to bring them.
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

    /* As in cx-chart: without it the crosshair takes the pointer's events and drag-to-zoom is dead. */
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

    ::ng-deep .u-axis.u-off,
    ::ng-deep .u-select.u-off,
    ::ng-deep .u-cursor-x.u-off,
    ::ng-deep .u-cursor-y.u-off,
    ::ng-deep .u-cursor-pt.u-off {
      display: none;
    }

    .readout {
      display: flex;
      position: absolute;
      flex-direction: column;
      gap: 2px;
      min-width: 150px;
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
      max-width: 260px;
      white-space: nowrap;
    }

    .readout i {
      flex: none;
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
export class MultiChart {
  /** What to draw. */
  readonly data = input.required<MultiChartData>();

  /** The stretch of the x axis on screen; `null` shows all of it. */
  readonly view = input<ChartWindow | null>(null);

  /** A stretch to mark: everything outside it is drawn washed out. */
  readonly range = input<ChartWindow | null>(null);

  /** The user zoomed: a drag across the plot, or a double click that shows everything (`null`). */
  readonly viewChange = output<ChartWindow | null>();

  /** Where the curves are drawn, so something under the chart can line up with them. */
  readonly plotBox = output<PlotBox>();

  private readonly host = viewChild.required<ElementRef<HTMLDivElement>>('host');
  private readonly theme = inject(Theme);
  private readonly skin = inject(Skin);

  /** What is under the pointer. */
  protected readonly readout = signal<Readout | null>(null);

  private plot: uPlot | null = null;
  private observer: ResizeObserver | null = null;
  private lastBox: PlotBox | null = null;

  /** The colour each curve was drawn in last, in their order: what a legend of the picture shows. */
  private strokes: readonly string[] = [];

  /** Name of the mark left when the chart finishes drawing. Read by the comparison's chart gate. */
  static readonly DrawnMark = 'cx-multi-chart-drawn';

  constructor() {
    afterNextRender(() => {
      this.observe();
      this.build();
    });

    effect(() => {
      this.data();
      this.theme.effective();
      this.skin.name();

      if (this.plot) {
        this.build();
      }
    });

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

  /**
   * The chart as a PNG, as it is on screen - the curves, the axes and the zoom - under a title and
   * a legend.
   *
   * The legend of a chart on screen is the card's, in the DOM; a picture of several captures
   * without one says nothing, so it is drawn into the picture, as is the unit of the y axis. All
   * on the surface the chart lies on, because uPlot's canvas is transparent and a transparent
   * picture pasted into a document of the other theme loses its axes. `null` before anything was
   * drawn.
   */
  toPng(title = ''): Promise<Blob | null> {
    const plot = this.plot;
    const element = this.host().nativeElement;
    const canvas = document.createElement('canvas');
    const context = canvas.getContext('2d');

    if (!plot || !context) {
      return Promise.resolve(null);
    }

    const source = plot.ctx.canvas;
    const data = this.data();
    const colors = readChartColors(element);

    // The canvas is in device pixels; everything drawn beside it is sized to match.
    const ratio = source.width / Math.max(1, element.getBoundingClientRect().width);
    const pad = 14 * ratio;
    const swatch = 10 * ratio;
    const legendFont = `${11 * ratio}px ${colors.font}`;
    const titleFont = `600 ${13 * ratio}px ${colors.font}`;
    const legendLine = 17 * ratio;
    const titleLine = title ? 22 * ratio : 0;

    context.font = legendFont;

    const widths = data.series.map((series) => swatch + 5 * ratio + context.measureText(series.label).width);
    const rows = wrapLegend(widths, source.width - 2 * pad, 14 * ratio);
    const header = pad + titleLine + rows.length * legendLine + 8 * ratio;

    // Sizing a canvas resets its context, so the fonts are set again below.
    canvas.width = source.width;
    canvas.height = source.height + header;

    context.fillStyle = colors.wash;
    context.fillRect(0, 0, canvas.width, canvas.height);
    context.textBaseline = 'middle';

    if (title) {
      context.font = titleFont;
      context.fillStyle = readToken(element, 'text', colors.axis);
      context.fillText(title, pad, pad + titleLine / 2);
    }

    context.font = legendFont;

    rows.forEach((row, line) => {
      const y = pad + titleLine + line * legendLine + legendLine / 2;
      let x = pad;

      for (const index of row) {
        context.fillStyle = this.strokes[index] ?? colors.series[index % colors.series.length];
        context.fillRect(x, y - 1.5 * ratio, swatch, 3 * ratio);
        context.fillStyle = colors.axis;
        context.fillText(data.series[index].label, x + swatch + 5 * ratio, y);
        x += widths[index] + 14 * ratio;
      }
    });

    context.drawImage(source, 0, header);

    if (data.yUnit) {
      context.fillStyle = colors.axis;
      context.fillText(data.yUnit, 6 * ratio, header + 5 * ratio);
    }

    return new Promise((resolve) => canvas.toBlob(resolve, 'image/png'));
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

    this.plot?.destroy();
    this.plot = null;
    element.replaceChildren();
    this.readout.set(null);

    const data = this.data();

    if (width === 0 || height === 0 || data.series.length === 0) {
      return;
    }

    const started = performance.now();
    const colors = readChartColors(element);
    const domain = domainOfAll(data.series);
    const strokes = data.series.map((series, index) => {
      const palette = colors.series[index % colors.series.length];

      return series.color ? readToken(element, series.color, palette) : palette;
    });
    const points = data.series.reduce((sum, series) => sum + series.x.length, 0);
    const renderer = new CurveRenderer(Math.max(1, Math.round(LINE_WIDTH * devicePixelRatio)));

    this.strokes = strokes;

    let ready = false;

    const axis = {
      stroke: colors.axis,
      grid: { stroke: colors.grid, width: 1 },
      ticks: { stroke: colors.grid, width: 1 },
      font: `11px ${colors.font}`,
    };

    this.plot = new uPlot(
      {
        mode: 2,
        width,
        height,
        legend: { show: false },
        hooks: {
          drawAxes: data.marks ? [(u) => drawMarks(u, data.marks!, colors)] : [],
          drawSeries: [(u, index) => renderer.draw(u, index, strokes[index - 1])],
          draw: [
            (u) => {
              this.washOutsideRange(u, colors.wash);
              performance.mark(MultiChart.DrawnMark, {
                detail: { points, series: data.series.length, buildMs: performance.now() - started },
              });
            },
          ],
          ready: [
            (u) => {
              ready = true;
              this.applyView(u, untracked(this.view));
              this.reportPlotBox(u);
            },
          ],
          setCursor: [(u) => this.readAt(u, strokes)],
          setScale: [
            (u, key) => {
              if (ready && key === 'x') {
                this.reportView(u, domain);
              }
            },
          ],
          setSize: [(u) => this.reportPlotBox(u)],
        },
        // The second mode drags both axes by default; a comparison zooms along x, as cx-chart does.
        // uPlot merges these options deeply, so the rest of the drag defaults stay.
        cursor: { drag: { x: true, y: false }, points: { show: false } },
        scales: {
          x: { time: false, auto: true },
          y: { auto: true, range: zeroRange },
        },
        axes: [
          { ...axis, values: data.xUnit ? withUnitAtEnd(data.xUnit) : undefined },
          { ...axis, size: data.yUnit ? 44 : 48 },
        ],
        series: [
          {},
          ...data.series.map((series, index) => ({
            label: series.label,
            stroke: strokes[index],
            width: LINE_WIDTH,
            facets: [
              { scale: 'x', auto: true },
              { scale: 'y', auto: true },
            ],
            paths: renderer.paths,
            points: { show: false },
          })),
        ],
      } as uPlot.Options,
      [null, ...data.series.map((series) => [series.x, series.y])] as unknown as uPlot.AlignedData,
      element,
    );
  }

  /** Moves the x scale to the view a caller asked for, at once (see cx-chart). */
  private applyView(plot: uPlot, view: ChartWindow | null): void {
    const domain = domainOfAll(this.data().series);
    const target = normalizeWindow(view, domain) ?? domain;

    if (!target || sameWindow(currentWindow(plot), target)) {
      return;
    }

    plot.batch(() => plot.setScale('x', { min: target.start, max: target.end }));
  }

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

  /** Each curve's value at the x under the pointer, found by bisection in its own x values. */
  private readAt(plot: uPlot, strokes: readonly string[]): void {
    const left = plot.cursor.left ?? -1;

    if (left < 0) {
      this.readout.set(null);

      return;
    }

    const data = this.data();
    const x = plot.posToVal(left, 'x');
    const yUnit = data.yUnit ? ` ${data.yUnit}` : '';
    const xUnit = data.xUnit ? ` ${data.xUnit}` : '';
    const lines = data.series.flatMap((series, at) => {
      const index = lastIndexAtOrBefore(series.x, x);

      if (index < 0 || (index === series.x.length - 1 && x > series.x[index])) {
        return [];
      }

      const value = series.y[index];
      const digits = data.digits ?? (Math.abs(value) >= 100 ? 1 : 2);

      return Number.isFinite(value) ? [{ label: series.label, value: `${value.toFixed(digits)}${yUnit}`, color: strokes[at] }] : [];
    });

    this.readout.set({
      left: plot.over.offsetLeft + left,
      top: plot.over.offsetTop + (plot.cursor.top ?? 0),
      flip: left > plot.over.clientWidth - 200,
      title: `${x.toFixed(2)}${xUnit}`,
      lines,
    });
  }
}

interface Readout {
  readonly left: number;
  readonly top: number;
  readonly flip: boolean;
  readonly title: string;
  readonly lines: readonly { label: string; value: string; color: string }[];
}

const linear = uPlot.paths.linear!();

/**
 * How a curve is drawn: uPlot's line where it has room, one filled pixel column per column where it
 * does not.
 *
 * Eight captures of a hundred thousand frames are eight curves with dozens of frames to every pixel
 * of the plot. Stroked as lines, as uPlot draws them, every column is a zigzag of antialiased
 * segments, and rasterising eight such paths made a pan miss a frame in two (measured: from two
 * curves on, while one stayed smooth). So where a curve has more points on screen than the plot has
 * pixels, each pixel column becomes one filled rectangle from the lowest to the highest value of its
 * frames - and of the last frame before them, so neighbouring columns touch and the curve stays one
 * line. That is the same envelope uPlot strokes for a crowded column, drawn as an axis-aligned fill,
 * which costs the canvas next to nothing. A frame-time spike stays a spike. Zoomed in to fewer
 * points than pixels, the curve is uPlot's line again.
 *
 * The visible stretch is found by bisection, one point beyond either edge, because in this data mode
 * uPlot hands a path builder the whole of every curve however far the chart is zoomed in.
 */
class CurveRenderer {
  /** The columns of each crowded curve, by series index: x, top and height, in canvas pixels. */
  private readonly columns = new Map<number, Float32Array>();

  constructor(private readonly lineWidth: number) {}

  readonly paths = (plot: uPlot, seriesIndex: number): uPlot.Series.Paths | null => {
    const [x, y] = plot.data[seriesIndex] as unknown as readonly [Float64Array, Float64Array];
    const { min: xMin, max: xMax } = plot.scales['x'];
    const { min: yMin, max: yMax } = plot.scales['y'];

    this.columns.delete(seriesIndex);

    if (xMin === undefined || xMax === undefined || yMin === undefined || yMax === undefined || x.length === 0 || xMax <= xMin) {
      return null;
    }

    const from = Math.max(0, lastIndexAtOrBefore(x, xMin));
    const to = Math.min(x.length - 1, lastIndexAtOrBefore(x, xMax) + 1);
    const { left, top, width, height } = plot.bbox;

    if (to - from + 1 <= width) {
      return to > from ? linear(plot, seriesIndex, from, to) : null;
    }

    this.columns.set(seriesIndex, foldColumns(x, y, from, to, { left, top, width, height, xMin, xMax, yMin, yMax }));

    return null;
  };

  /** Draws the columns of a crowded curve, inside the plot, in the curve's colour. */
  readonly draw = (plot: uPlot, seriesIndex: number, color: string): void => {
    const columns = this.columns.get(seriesIndex);

    if (!columns) {
      return;
    }

    const context = plot.ctx;
    const { left, top, width, height } = plot.bbox;
    const thickness = this.lineWidth;
    const half = thickness / 2;

    context.save();
    context.beginPath();
    context.rect(left, top, width, height);
    context.clip();
    context.fillStyle = color;

    for (let at = 0; at < columns.length; at += 3) {
      context.fillRect(columns[at] - half, columns[at + 1] - half, thickness, Math.max(columns[at + 2], 0) + thickness);
    }

    context.restore();
  };
}

function zeroRange(_: uPlot, min: number, max: number): uPlot.Range.MinMax {
  return [Math.min(0, Number.isFinite(min) ? min : 0), Number.isFinite(max) && max > 0 ? max * 1.04 : 1];
}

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
