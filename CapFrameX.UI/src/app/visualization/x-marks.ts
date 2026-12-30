import type uPlot from 'uplot';

import { ChartColors } from './chart-colors';

/** A place on the x axis worth a line of its own. */
export interface XMark {
  readonly x: number;
  readonly label: string;
}

/** The frame time of the common refresh rates, as 1.x marks them in its distributions. */
export const REFRESH_RATES: readonly XMark[] = [240, 144, 120, 90, 60, 30].map((rate) => ({ x: 1000 / rate, label: `${rate} Hz` }));

/** Where a mark is drawn, and its label where there is room for it. */
export interface PlacedMark {
  readonly at: number;
  readonly label: string | null;
}

/**
 * The marks inside the plot, from left to right. A label stands to the right of its line and is left out where it would reach the next
 * line or the edge of the plot: 120 and 144 Hz are a millisecond apart.
 */
export function placeMarks(
  marks: readonly XMark[],
  positionOf: (x: number) => number,
  { left, right }: { readonly left: number; readonly right: number },
  widthOf: (label: string) => number,
  gap: number,
): PlacedMark[] {
  const inside = marks
    .map((mark) => ({ at: positionOf(mark.x), label: mark.label }))
    .filter(({ at }) => at >= left && at <= right)
    .sort((a, b) => a.at - b.at);

  return inside.map(({ at, label }, index) => ({ at, label: at + gap + widthOf(label) + gap <= (inside[index + 1]?.at ?? right) ? label : null }));
}

/** Draws them, before the curves are, which stay on top. */
export function drawMarks(plot: uPlot, marks: readonly XMark[], colors: ChartColors): void {
  const { left, top, width, height } = plot.bbox;
  const context = plot.ctx;
  const ratio = devicePixelRatio;
  const gap = 4 * ratio;

  context.save();
  context.font = `${10 * ratio}px ${colors.font}`;
  context.textAlign = 'left';
  context.textBaseline = 'top';
  context.lineWidth = Math.max(1, Math.round(ratio));
  context.setLineDash([4 * ratio, 3 * ratio]);
  context.strokeStyle = colors.axis;
  context.fillStyle = colors.axis;

  for (const mark of placeMarks(marks, (x) => plot.valToPos(x, 'x', true), { left, right: left + width }, (label) => context.measureText(label).width, gap)) {
    const at = Math.round(mark.at) + (context.lineWidth % 2) / 2;

    context.globalAlpha = 0.45;
    context.beginPath();
    context.moveTo(at, top);
    context.lineTo(at, top + height);
    context.stroke();

    if (mark.label) {
      context.globalAlpha = 1;
      context.fillText(mark.label, at + gap, top + gap);
    }
  }

  context.restore();
}
